import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/rfc9180/x25519-sha256-chacha20poly1305-base.json` (RFC 9180 A.2.1). CryptoKit picks its own ephemeral
/// key, so the vector is checked from the recipient's side: CryptoKit must derive the vector's key and nonces.
struct HPKERFC9180Tests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("rfc9180/x25519-sha256-chacha20poly1305-base.json")
    }

    @Test func theSuiteIsVS1s() throws {
        #expect(try vector["mode"].int64 == 0)
        #expect(try vector["kem_id"].int64 == 0x20)
        #expect(try vector["kdf_id"].int64 == 1)
        #expect(try vector["aead_id"].int64 == 3)
    }

    @Test func keyPairsMatch() throws {
        let ephemeral = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["skEm"].hex)
        let recipient = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["skRm"].hex)
        #expect(ephemeral.publicKey.rawRepresentation == (try vector["pkEm"].hex))
        #expect(recipient.publicKey.rawRepresentation == (try vector["pkRm"].hex))
        #expect(try vector["enc"].hex == (try vector["pkEm"].hex))
    }

    /// Each listed ciphertext is ChaCha20-Poly1305 under the vector's key and nonce (base_nonce XOR sequence).
    @Test func theListedCiphertextsUseTheKeyScheduleOfTheVector() throws {
        let key = SymmetricKey(data: try vector["key"].hex)
        let baseNonce = try vector["base_nonce"].hex
        for item in try vector["encryptions"].array {
            let nonce = Self.nonce(baseNonce, sequence: UInt64(try item["sequence"].int64))
            #expect(nonce == (try item["nonce"].hex))
            let sealed = try ChaChaPoly.seal(try item["pt"].hex, using: key, nonce: try ChaChaPoly.Nonce(data: nonce),
                                             authenticating: try item["aad"].hex)
            #expect(sealed.ciphertext + sealed.tag == (try item["ct"].hex))
        }
    }

    /// CryptoKit's recipient opens every listed ciphertext in order. Sequence numbers the vector skips are filled with
    /// ciphertexts made under the vector's key, so a CryptoKit context with any other key schedule fails.
    @Test func cryptoKitOpensEveryEncryptionInSequence() throws {
        let recipientKey = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["skRm"].hex)
        var recipient = try HPKE.Recipient(privateKey: recipientKey, ciphersuite: VS1HPKE.ciphersuite,
                                           info: try vector["info"].hex, encapsulatedKey: try vector["enc"].hex)
        let key = SymmetricKey(data: try vector["key"].hex)
        let baseNonce = try vector["base_nonce"].hex
        var next: UInt64 = 0
        for item in try vector["encryptions"].array {
            let sequence = UInt64(try item["sequence"].int64)
            while next < sequence {
                let filler = try ChaChaPoly.seal(Data([UInt8(next & 0xff)]), using: key,
                                                 nonce: try ChaChaPoly.Nonce(data: Self.nonce(baseNonce, sequence: next)))
                _ = try recipient.open(filler.ciphertext + filler.tag, authenticating: Data())
                next += 1
            }
            let opened = try recipient.open(try item["ct"].hex, authenticating: try item["aad"].hex)
            #expect(opened == (try item["pt"].hex))
            next += 1
        }
        #expect(next == 257)
    }

    @Test func theKitsOpenRefusesAWrongInfo() throws {
        let recipientKey = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["skRm"].hex)
        let first = try vector["encryptions"].array[0]
        let sealed = HPKESealed(encapsulatedKey: try vector["enc"].hex, ciphertext: try first["ct"].hex)
        let aad = try first["aad"].hex
        #expect(try VS1HPKE.open(sealed, with: recipientKey, info: try vector["info"].hex, aad: aad) == (try first["pt"].hex))
        #expect(throws: VS1Error.authenticationFailed) {
            try VS1HPKE.open(sealed, with: recipientKey, info: Data("other".utf8), aad: aad)
        }
    }

    @Test func sealAndOpenRoundTrip() throws {
        let recipient = Curve25519.KeyAgreement.PrivateKey()
        let sealed = try VS1HPKE.seal(Data("synthetic".utf8), to: recipient.publicKey, info: Data("i".utf8))
        #expect(sealed.encapsulatedKey.count == VS1HPKE.encapsulatedKeySize)
        #expect(try VS1HPKE.open(sealed, with: recipient, info: Data("i".utf8)) == Data("synthetic".utf8))
    }

    private static func nonce(_ base: Data, sequence: UInt64) -> Data {
        var bytes = Array(base)
        for index in 0..<8 {
            bytes[bytes.count - 1 - index] ^= UInt8((sequence >> (8 * UInt64(index))) & 0xff)
        }
        return Data(bytes)
    }
}
