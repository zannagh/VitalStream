import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `vs1/client-write.json` on the phone: it builds each published message, the published signatures verify (and the refused
/// ones do not), a value that is not finite has no message, and the signing key's eight words are under `api-signer`.
struct ClientWriteVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/client-write.json")
    }

    @Test func acceptedMessagesAreThePublishedOnes_AndVerify() throws {
        let key = try vector["client_public_key"].hex
        for entry in try vector["accepted"].array {
            let message = try #require(try message(entry))
            let name = try entry["name"].string
            let expected = try entry["message"].hex
            #expect(message == expected, "\(name)")
            let signature = try entry["signature"].hex
            #expect(Ed25519Signature.isValid(signature, of: message, publicKey: key), "\(name)")
        }
    }

    @Test func refusedSignaturesDoNotVerify() throws {
        let key = try vector["client_public_key"].hex
        for entry in try vector["refused"].array {
            let message = try #require(try message(entry))
            let name = try entry["name"].string
            let signature = try entry["signature"].hex
            #expect(!Ed25519Signature.isValid(signature, of: message, publicKey: key), "\(name)")
        }
    }

    @Test func aValueThatIsNotFiniteHasNoMessage() throws {
        for entry in try vector["not_signable"].array {
            let text = try entry["value"].string
            let value = try #require(Double(text == "Infinity" ? "inf" : text == "-Infinity" ? "-inf" : text))
            let message = ClientWriteSignature.createMessage(
                userId: UUID(), credentialId: UUID(), idempotencyKey: "k", type: "HKQuantityTypeIdentifierBodyMass",
                startUs: 1, endUs: 1, value: value, unit: "kg", cycleStart: nil, signedAtMs: 1)
            #expect(message == nil, "\(text)")
        }
    }

    @Test func theSigningKeysWordsAreUnderItsOwnRole() throws {
        let key = try vector["client_public_key"].hex
        let fingerprint = try Fingerprint.of(key, role: .apiSigner)
        let expected = try vector["client_fingerprint"].hex
        #expect(fingerprint == expected)
        let words = try FingerprintWords.words(for: fingerprint)
        let published = try vector["client_words"].array.map { try $0.string }
        #expect(words == published)
        let asReceiver = try Fingerprint.of(key, role: .apiReceiver)
        #expect(asReceiver != fingerprint)
    }

    private func message(_ entry: JSON) throws -> Data? {
        let (user, credential, key) = (try entry["user_id"].uuid, try entry["credential_id"].uuid, try entry["idempotency_key"].string)
        let signedAt = try entry["signed_at_ms"].int64
        if try entry["operation"].string == "delete" {
            return ClientWriteSignature.deleteMessage(
                userId: user, credentialId: credential, idempotencyKey: key, sampleUuid: try entry["sample_uuid"].uuid, signedAtMs: signedAt)
        }
        let unit = entry["unit"].isNull ? nil : try entry["unit"].string
        let cycle = entry["cycle_start"].isNull ? nil : try entry["cycle_start"].bool
        return ClientWriteSignature.createMessage(
            userId: user, credentialId: credential, idempotencyKey: key, type: try entry["type"].string,
            startUs: try entry["start_us"].int64, endUs: try entry["end_us"].int64, value: try entry["value"].double,
            unit: unit, cycleStart: cycle, signedAtMs: signedAt)
    }
}
