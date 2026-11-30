import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/wraps.json` (the device seal is in `DeviceSealVectorTests`). The phone never opens wraps, and
/// CryptoKit has neither XChaCha20-Poly1305 nor Argon2id, so the kit reproduces the two inputs of each wrap, its
/// key-encryption key and its AAD, byte for byte. A `must_fail` case passes when the kit refuses its inputs or derives a
/// different key or AAD, which an AEAD cannot open.
struct WrapVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/wraps.json")
    }

    @Test func argon2idInputsAreNFCNormalizedUTF8() throws {
        for item in try vector["argon2id"].array {
            let passphrase = try item["passphrase"].string
            let name = try item["name"].string
            let expected = item["nfc_utf8"].isNull ? Data(passphrase.utf8) : try item["nfc_utf8"].hex
            #expect(try PassphraseEncoding.bytes(passphrase) == expected, "\(name)")
        }
    }

    @Test func passphraseWrapMatches() throws {
        let wrap = vector["passphrase_wrap"]
        let inputs = try WrapInputs.derive(kind: "passphrase", fields: wrap)
        #expect(inputs.kek == (try wrap["kek"].hex))
        #expect(inputs.aad == (try wrap["aad"].hex))
        #expect(try WrapInputs.parameters(wrap).field().isEmpty == false)
    }

    @Test func recoveryWrapMatches() throws {
        let wrap = vector["recovery_wrap"]
        let code = try RecoveryCode(bytes: try wrap["code"].hex)
        #expect(code.formatted() == (try wrap["code_text"].string))
        let inputs = try WrapInputs.derive(kind: "recovery", fields: wrap)
        #expect(inputs.kek == (try wrap["kek"].hex))
        #expect(inputs.aad == (try wrap["aad"].hex))
    }

    @Test func recoveryCodesParseLikeTheServer() throws {
        let cases = try vector["recovery_parse"].array
        #expect(cases.count == 10)
        for item in cases {
            let text = try item["text"].string
            if item["code"].isNull {
                #expect(throws: VS1Error.invalidSecret, "\(text)") { try RecoveryCode(parsing: text) }
            } else {
                let parsed = try RecoveryCode(parsing: text)
                #expect(parsed.key.withUnsafeBytes { Data($0) } == (try item["code"].hex), "\(text)")
            }
        }
    }

    @Test func credentialWrapMatchesAndTheVerifierIsNotTheKEK() throws {
        let wrap = vector["credential_wrap"]
        let inputs = try WrapInputs.derive(kind: "credential", fields: wrap)
        #expect(inputs.kek == (try wrap["kek"].hex))
        #expect(inputs.aad == (try wrap["aad"].hex))
        let verifier = try KEKDerivation.credentialVerifier(secret: SymmetricKey(data: try wrap["secret"].hex),
                                                            credentialId: try wrap["credential_id"].uuid)
        #expect(verifier.withUnsafeBytes { Data($0) } == (try wrap["verifier"].hex))
        #expect(verifier.withUnsafeBytes { Data($0) } != inputs.kek)
        let group = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try wrap["group_private_key"].hex)
        #expect(group.publicKey.rawRepresentation == (try wrap["group_public_key"].hex))
    }

    @Test func rootSealsMatch() throws {
        let seals = try vector["root_seals"].array
        #expect(seals.count == 2)
        for seal in seals {
            let name = try seal["name"].string
            #expect(try WrapInputs.rootSealAAD(seal) == (try seal["aad"].hex), "\(name)")
        }
        let identity = seals[0]
        let key = try Curve25519.Signing.PrivateKey(rawRepresentation: try identity["private_key"].hex)
        #expect(key.publicKey.rawRepresentation == (try identity["public_key"].hex))
    }

    /// Every `must_fail` case except the device seal's. Two need primitives CryptoKit lacks (a wrong passphrase needs
    /// Argon2id, a flipped ciphertext needs XChaCha20-Poly1305); they are counted, not hidden.
    @Test func mustFailCasesAreRefusedOrDeriveOtherInputs() throws {
        let cases = try vector["must_fail"].array.filter { try $0["wrap"].string != "device" }
        #expect(cases.count == 26)
        var notCheckable: [String] = []
        for item in cases {
            let name = try item["name"].string
            switch try WrapInputs.mustFailResult(item, vector: vector) {
            case .refused, .differs:
                break
            case .matches:
                Issue.record("\(try item["wrap"].string): \(name) derived the original inputs")
            case .needsMissingPrimitive:
                notCheckable.append(name)
            }
        }
        #expect(notCheckable.sorted() == ["flipped ciphertext", "wrong passphrase"])
    }
}
