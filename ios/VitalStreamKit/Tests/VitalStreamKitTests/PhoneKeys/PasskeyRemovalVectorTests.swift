import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's signed removal of a passkey builds the published message; the published signature verifies there, and the
/// phone's own signature (CryptoKit's differ each time) verifies under the same key.
struct PasskeyRemovalVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/passkey-removal.json")
    }

    @Test func theMessageIsThePublishedOne_AndBothSignaturesVerify() throws {
        let entry = try #require(try vector["accepted"].array.first)
        let user = try entry["user_id"].uuid
        let passkey = try entry["passkey_id"].uuid
        let atMs = try entry["at_ms"].int64
        let message = try PasskeyRemovalSignature.message(userId: user, passkeyId: passkey, atMs: atMs)
        let expected = try entry["message"].hex
        #expect(message == expected)
        let key = try Curve25519.Signing.PrivateKey(rawRepresentation: try entry["upload_seed"].hex)
        let publicKey = try entry["upload_public_key"].hex
        #expect(key.publicKey.rawRepresentation == publicKey)
        let published = try entry["signature"].hex
        #expect(key.publicKey.isValidSignature(published, for: message))
        let own = try PasskeyRemovalSignature.sign(userId: user, passkeyId: passkey, atMs: atMs, with: key)
        #expect(key.publicKey.isValidSignature(own, for: message))
    }

    @Test func refusedSignaturesDoNotVerify() throws {
        for entry in try vector["refused"].array {
            let message = try PasskeyRemovalSignature.message(
                userId: try entry["user_id"].uuid, passkeyId: try entry["passkey_id"].uuid, atMs: try entry["at_ms"].int64)
            let key = try Curve25519.Signing.PublicKey(rawRepresentation: try entry["upload_public_key"].hex)
            let signature = try entry["signature"].hex
            let name = try entry["name"].string
            #expect(!key.isValidSignature(signature, for: message), "\(name)")
        }
    }
}
