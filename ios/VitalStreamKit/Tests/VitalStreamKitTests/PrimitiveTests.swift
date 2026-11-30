import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Padding, key rules and constant-time comparison, beyond what the vectors cover.
struct PrimitiveTests {
    @Test(arguments: [0, 1, 63, 64, 65, 127, 128])
    func paddingRoundTrips(length: Int) throws {
        let payload = Data(repeating: 0x41, count: length)
        let padded = PayloadPadding.pad(payload)
        #expect(padded.count == (length / 64 + 1) * 64)
        #expect(try PayloadPadding.unpad(padded) == payload)
    }

    @Test func badPaddingIsRefused() {
        #expect(throws: VS1Error.invalidPadding) { try PayloadPadding.unpad(Data()) }
        #expect(throws: VS1Error.invalidPadding) { try PayloadPadding.unpad(Data(count: 64)) }
        #expect(throws: VS1Error.invalidPadding) { try PayloadPadding.unpad(Data([0x80]) + Data(count: 62)) }
        var late = Data(count: 128)
        late[10] = 0x80
        #expect(throws: VS1Error.invalidPadding) { try PayloadPadding.unpad(late) }
        var trailing = Data(count: 64)
        trailing[0] = 0x80
        trailing[63] = 0x01
        #expect(throws: VS1Error.invalidPadding) { try PayloadPadding.unpad(trailing) }
    }

    @Test func x25519RulesRefuseSmallOrderAndNonCanonicalKeys() throws {
        let prime = try #require(Data(hex: "edffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f"))
        let topBit = try #require(Data(hex: "0900000000000000000000000000000000000000000000000000000000000080"))
        let base = try #require(Data(hex: "0900000000000000000000000000000000000000000000000000000000000000"))
        #expect(!PublicKeyRules.isAcceptableX25519(Data(count: 32)))
        #expect(!PublicKeyRules.isAcceptableX25519(prime))
        #expect(!PublicKeyRules.isAcceptableX25519(topBit))
        #expect(!PublicKeyRules.isAcceptableX25519(Data(count: 31)))
        #expect(PublicKeyRules.isAcceptableX25519(base))
    }

    @Test func ed25519RulesRefuseSmallOrderKeys() throws {
        let identity = try #require(Data(hex: "0100000000000000000000000000000000000000000000000000000000000000"))
        let signed = try #require(Data(hex: "0100000000000000000000000000000000000000000000000000000000000080"))
        #expect(!PublicKeyRules.isAcceptableEd25519(identity))
        #expect(!PublicKeyRules.isAcceptableEd25519(signed))
    }

    @Test func signaturesWithASmallOrderRAreRefused() throws {
        let identity = try #require(Data(hex: "0100000000000000000000000000000000000000000000000000000000000000"))
        #expect(Ed25519Signature.hasSmallOrderR(identity + Data(count: 32)))
        let key = Curve25519.Signing.PrivateKey()
        let signature = try key.signature(for: Data("synthetic".utf8))
        #expect(!Ed25519Signature.hasSmallOrderR(signature))
        #expect(Ed25519Signature.isValid(signature, of: Data("synthetic".utf8), publicKey: key.publicKey.rawRepresentation))
    }

    @Test func hpkeRefusesASmallOrderEncapsulatedKey() {
        let recipient = Curve25519.KeyAgreement.PrivateKey()
        let sealed = HPKESealed(encapsulatedKey: Data(count: 32), ciphertext: Data(count: 48))
        #expect(throws: VS1Error.authenticationFailed) { try VS1HPKE.open(sealed, with: recipient, info: Data()) }
    }

    @Test func constantTimeEquals() {
        #expect(ConstantTime.equals(Data([1, 2, 3]), Data([1, 2, 3])))
        #expect(!ConstantTime.equals(Data([1, 2, 3]), Data([1, 2, 4])))
        #expect(!ConstantTime.equals(Data([1, 2]), Data([1, 2, 3])))
        #expect(ConstantTime.equals(Data(), Data()))
    }
}
