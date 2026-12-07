import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The proof that the server holds no manifest: only its signed answer, for this account, from the pinned key, fresh.
struct NoServerManifestTests {
    private let key = Curve25519.Signing.PrivateKey()
    private let user = UUID()
    private let now = Date(timeIntervalSince1970: 1_767_225_600)

    private var nowMs: Int64 {
        Int64(now.timeIntervalSince1970 * 1000)
    }

    private var pinned: Data {
        get throws {
            try Fingerprint.of(key.publicKey.rawRepresentation, role: .queueSigning)
        }
    }

    @Test func theSignedAnswerProvesIt() throws {
        let proof = try NoServerManifest(answer: try answer(), userId: user, queueSigningFingerprint: try pinned, now: now)
        #expect(proof.userId == user)
        let late = now.addingTimeInterval(NoManifestStatement.maxAge)
        #expect(try NoServerManifest(answer: try answer(), userId: user, queueSigningFingerprint: try pinned, now: late).userId == user)
    }

    @Test func anythingElseProvesNothing() throws {
        let other = Curve25519.Signing.PrivateKey()
        let refused: [(String, Data, UUID, Data, Date)] = [
            ("a manifest", try answer(manifest: "AAAA"), user, try pinned, now),
            ("no manifest key", try answer(manifest: nil), user, try pinned, now),
            ("another account", try answer(), UUID(), try pinned, now),
            ("another key", try answer(signer: other), user, try pinned, now),
            ("another pinned key", try answer(), user, try Fingerprint.of(other.publicKey.rawRepresentation, role: .queueSigning), now),
            ("too old", try answer(), user, try pinned, now.addingTimeInterval(NoManifestStatement.maxAge + 1)),
            ("not JSON", Data("409".utf8), user, try pinned, now),
        ]
        for (name, body, account, fingerprint, at) in refused {
            #expect(throws: PhoneManifestSigningError.newAccountUnproven, "\(name)") {
                try NoServerManifest(answer: body, userId: account, queueSigningFingerprint: fingerprint, now: at)
            }
        }
    }

    /// The body as `GET /sync/v1/phone-manifest` gives it; `manifest` is JSON null unless named, left out when nil.
    private func answer(manifest: String? = "null", signer: Curve25519.Signing.PrivateKey? = nil) throws -> Data {
        let signature = try (signer ?? key).signature(for: try NoManifestStatement.message(userId: user, issuedAtMs: nowMs))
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
