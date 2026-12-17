import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for what a phone-keyed account does after its setup: its other paths from `FakeSyncServer`, the setup's
/// completion recorded (and named as the head), the credential grants, the phone manifests and their seals, and the head
/// it names.
final class FakeMoveServer: DeviceRequesting {
    let base: FakeSyncServer
    let completions = Locked([Data]())
    /// The hash of the manifest the server stored last, if any.
    let head = Locked<Data?>(nil)
    /// The counter the head names: that of the last completed manifest (the genesis: 1).
    let headCounter = Locked(1)
    /// What `GET /sync/v1/credential-grants` answers (JSON), and what the phone posted to it and to the phone manifests.
    let credentials = Locked(Data("[]".utf8))
    let grantUploads = Locked([Data]())
    /// Whether the next grant upload fails before the server takes it.
    let failNextGrantUpload = Locked(false)
    /// How the server refuses the next grant upload: the intake's reason (409 with one), or a status without it.
    let refuseNextGrantUpload = Locked<FakeRefusal?>(nil)
    let manifestUploads = Locked([Data]())
    /// What the phone posted to the phone manifest's seals, and whether the next manifest upload's reply is lost.
    let sealUploads = Locked([Data]())
    let loseNextManifestReply = Locked(false)
    /// The status the next seal upload is refused with, before anything of it is stored.
    let refuseNextSeals = Locked<Int?>(nil)
    /// How the next manifest upload is refused: a status before the intake runs (the middleware, a proxy), or the intake's
    /// own reason, which it gives only when the upload holds a manifest it has not stored (else it answers 200).
    let refuseNextManifest = Locked<FakeRefusal?>(nil)
    /// The status every head read answers with while set (a 404 for a head the anchor does not vouch for, say).
    let refuseHeadReads = Locked<Int?>(nil)
    /// The seals the server holds, by group (`FakeMoveServer+ManifestIntake`); the manifests it stored, and what the newest lists.
    let heldSeals = Locked([String: PhoneMoveSeal]())
    let storedManifests = Locked([Data]())
    let listedGroups = Locked<[ManifestGroupKey]?>(nil)

    init(_ base: FakeSyncServer) {
        self.base = base
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if path == PhoneSetupPaths.complete {
            return try complete(body ?? Data())
        }
        if path == "sync/v1/credential-grants" {
            return try credentialGrants(method, body, readingRefusal: false)
        }
        if path == "sync/v1/phone-manifest/seals" {
            return try takeSeals(body ?? Data())
        }
        if path == "sync/v1/phone-manifest" {
            return try takeManifests(body ?? Data(), readingRefusal: false)
        }
        if path == "sync/v1/phone-move/head" {
            if let status = refuseHeadReads.withLock({ $0 }) {
                throw FakeRefusal.surfaced(status)
            }
            guard let hash = head.withLock({ $0 }) else {
                throw FakeRefusal.surfaced(404)
            }
            return try JSONSerialization.data(withJSONObject: ["counter": headCounter.withLock { $0 }, "hash": hash.base64EncodedString()])
        }
        return try await base.send(path, method: method, body: body)
    }

    func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        if path == "sync/v1/credential-grants" {
            return try credentialGrants(method, body, readingRefusal: true)
        }
        guard path == "sync/v1/phone-manifest" else {
            return try await send(path, method: method, body: body)
        }
        return try takeManifests(body ?? Data(), readingRefusal: true)
    }

    private func credentialGrants(_ method: String, _ body: Data?, readingRefusal: Bool) throws -> Data {
        if method == "GET" {
            return credentials.withLock { $0 }
        }
        if failNextGrantUpload.withLock({ fail in defer { fail = false }; return fail }) {
            throw URLError(.networkConnectionLost)
        }
        if let refusal = refuseNextGrantUpload.withLock({ refuse in defer { refuse = nil }; return refuse }) {
            throw refusal.surfaced(readingRefusal: readingRefusal)
        }
        grantUploads.withLock { $0.append(body ?? Data()) }
        return Data()
    }

    private func complete(_ body: Data) throws -> Data {
        completions.withLock { $0.append(body) }
        let fields = try JSONSerialization.jsonObject(with: body) as? [String: Any]
        let manifest = Data(base64Encoded: fields?["manifest"] as? String ?? "") ?? Data()
        head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        if let parsed = try? SignedPhoneManifest(parsing: manifest) {
            headCounter.withLock { $0 = Int(parsed.manifest.counter) }
        }
        return Data("{}".utf8)
    }
}
