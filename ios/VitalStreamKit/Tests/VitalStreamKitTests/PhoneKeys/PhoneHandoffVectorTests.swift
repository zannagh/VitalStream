import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's signed handoff builds the published message, which the published signature and the phone's own signature
/// both verify (CryptoKit's signatures differ each time).
struct PhoneHandoffVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/phone-handoff.json")
    }

    @Test func theMessageIsThePublishedOne_AndBothSignaturesVerify() throws {
        let entry = try #require(try vector["accepted"].array.first)
        let message = try PhoneHandoffSignature.message(
            userId: try entry["user_id"].uuid, handoffId: try entry["handoff_id"].uuid, toDeviceId: try entry["to_device_id"].uuid,
            toUploadKey: try entry["to_upload_key"].hex, enc: try entry["enc"].hex, ciphertext: try entry["ciphertext"].hex,
            atMs: try entry["at_ms"].int64)
        let expected = try entry["message"].hex
        #expect(message == expected)
        let key = try Curve25519.Signing.PrivateKey(rawRepresentation: try entry["upload_seed"].hex)
        let published = try entry["signature"].hex
        #expect(key.publicKey.isValidSignature(published, for: message))
        let own = try key.signature(for: message)
        #expect(key.publicKey.isValidSignature(own, for: message))
    }
}
