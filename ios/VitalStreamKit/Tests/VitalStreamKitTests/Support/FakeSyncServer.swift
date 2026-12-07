import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server that signs real manifests with test keys and records what it is sent. No network.
final class FakeSyncServer: DeviceRequesting {
    struct State {
        var keys = TestKeys()
        var counter: Int64 = 1
        var groupEpoch: Int64 = 1
        var statementAge: TimeInterval = 0
        var requests: [(path: String, body: Data?)] = []
        /// Thrown by the next POSTs, one each.
        var postFailures: [any Error] = []
        /// As the real server, one signed form per manifest: CryptoKit signs differently every time.
        var signed: [Data: Data] = [:]
    }

    static let userId = UUID(uuidString: "00000000-0000-4000-8000-000000000001")!
    static let now = PairingFixtures.now

    let state = Locked(State())

    var posts: [(path: String, body: Data?)] {
        state.withLock { $0.requests.filter { $0.body != nil } }
    }

    var batches: [UploadBatch] {
        posts.filter { $0.path.hasSuffix("batches") }
            .compactMap { try? JSONDecoder().decode(UploadBatch.self, from: $0.body ?? Data()) }
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        let failure: (any Error)? = state.withLock { state in
            state.requests.append((path, body))
            return method == "POST" && !state.postFailures.isEmpty ? state.postFailures.removeFirst() : nil
        }
        if let failure {
            throw failure
        }
        return method == "GET" ? try envelope() : Data()
    }

    private func envelope() throws -> Data {
        let (keys, counter, groupEpoch, age) = state.withLock {
            ($0.keys, $0.counter, $0.groupEpoch, $0.statementAge)
        }
        let manifest = keys.manifest(counter: counter, groupEpoch: groupEpoch)
        let signed = try stored(manifest, keys: keys)
        let issued = Int64((Self.now.timeIntervalSince1970 - age) * 1000)
        let message = try SyncFreshness.message(userId: manifest.userId, signedManifest: signed, issuedAtMs: issued)
        return try JSONEncoder().encode(ManifestEnvelope(
            manifest: signed, issuedAtMs: issued, freshnessSignature: try keys.queueSigning.signature(for: message)))
    }

    /// The bytes this server signed for `manifest` (signed once, kept), as its manifest endpoint gives them.
    func signed(_ manifest: KeyManifest, keys: TestKeys) throws -> Data {
        try stored(manifest, keys: keys)
    }

    private func stored(_ manifest: KeyManifest, keys: TestKeys) throws -> Data {
        let body = try manifest.body()
        if let signed = state.withLock({ $0.signed[body] }) {
            return signed
        }
        let signed = try keys.sign(manifest)
        state.withLock { $0.signed[body] = signed }
        return signed
    }
}
