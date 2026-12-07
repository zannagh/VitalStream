import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The proof that the server holds no manifest: only its signed answer to this phone's challenge, for this account, from
/// the key pinned at pairing, fresh.
struct NoServerManifestTests {
    private let key = Curve25519.Signing.PrivateKey()
    private let user = UUID()
    private let challenge = NoServerManifest.challenge()
    private let now = Date(timeIntervalSince1970: 1_767_225_600)

    private var nowMs: Int64 {
        Int64(now.timeIntervalSince1970 * 1000)
    }

    @Test func theSignedAnswerToThisChallengeProvesIt() throws {
        let proof = try NoServerManifest(
            answer: try answer(), challenge: challenge, userId: user, pairing: try pairing(), now: now)
        #expect(proof.userId == user)
        let late = now.addingTimeInterval(NoManifestStatement.maxAge)
        let later = try NoServerManifest(
            answer: try answer(), challenge: challenge, userId: user, pairing: try pairing(), now: late)
        #expect(later.userId == user)
        #expect(challenge.count == 32)
        #expect(NoServerManifest.challenge() != challenge)
    }

    @Test func anythingElseProvesNothing() throws {
        let other = Curve25519.Signing.PrivateKey()
        let refused: [(String, Data, Data, UUID, PairingRecord, Date)] = [
            ("a manifest", try answer(manifest: "AAAA"), challenge, user, try pairing(), now),
            ("no manifest key", try answer(manifest: nil), challenge, user, try pairing(), now),
            ("another account", try answer(), challenge, UUID(), try pairing(), now),
            ("another challenge", try answer(), NoServerManifest.challenge(), user, try pairing(), now),
            ("another key", try answer(signer: other), challenge, user, try pairing(), now),
            ("another pinned key", try answer(), challenge, user, try pairing(other), now),
            ("too old", try answer(), challenge, user, try pairing(), now.addingTimeInterval(NoManifestStatement.maxAge + 1)),
            ("not JSON", Data("409".utf8), challenge, user, try pairing(), now),
        ]
        for (name, body, sent, account, record, at) in refused {
            #expect(throws: PhoneManifestSigningError.newAccountUnproven, "\(name)") {
                try NoServerManifest(answer: body, challenge: sent, userId: account, pairing: record, now: at)
            }
        }
    }

    /// The pairing record pins the queue-signing key's fingerprint; the proof takes it only from there.
    private func pairing(_ pinned: Curve25519.Signing.PrivateKey? = nil) throws -> PairingRecord {
        PairingRecord(
            server: try #require(ServerAddress("https://vitalstream.test")), deviceId: UUID(),
            identityKeyFingerprint: Data(count: 32),
            queueSigningKeyFingerprint: try Fingerprint.of((pinned ?? key).publicKey.rawRepresentation, role: .queueSigning),
            pairedAt: now)
    }

    /// The body as `GET /sync/v1/phone-manifest` gives it; `manifest` is JSON null unless named, left out when nil.
    private func answer(manifest: String? = "null", signer: Curve25519.Signing.PrivateKey? = nil) throws -> Data {
        let message = try NoManifestStatement.message(userId: user, issuedAtMs: nowMs, challenge: challenge)
        let signature = try (signer ?? key).signature(for: message)
        var fields = [
            "\"issuedAtMs\":\(nowMs)",
            "\"signature\":\"\(signature.base64EncodedString())\"",
            "\"queueSigningKey\":\"\((signer ?? key).publicKey.rawRepresentation.base64EncodedString())\"",
        ]
        if let manifest {
            fields.insert("\"manifest\":" + (manifest == "null" ? "null" : "\"\(manifest)\""), at: 0)
        }
        return Data("{\(fields.joined(separator: ","))}".utf8)
    }
}
