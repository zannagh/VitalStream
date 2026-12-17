import Foundation
@testable import VitalStreamKit

/// A server of a phone-keyed account: it names the queue-signing key at `GET /sync/v1/phone-manifest` and records what it
/// is sent. The account's keys are the phone's (`FixtureSlots` reads them from `State`). No network.
final class FakeSyncServer: DeviceRequesting {
    struct State {
        var keys = TestKeys()
        var counter: Int64 = 1
        var groupEpoch: Int64 = 1
        var requests: [(path: String, body: Data?)] = []
        /// Thrown by the next POSTs, one each.
        var postFailures: [any Error] = []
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
        return method == "GET" && path.hasPrefix("sync/v1/phone-manifest") ? try phoneManifest() : Data()
    }

    /// The answer of `GET /sync/v1/phone-manifest`: the account's queue-signing key (the manifest itself is the phone's).
    private func phoneManifest() throws -> Data {
        let queueSigning = state.withLock { $0.keys.queueSigning.publicKey.rawRepresentation }
        return try JSONSerialization.data(withJSONObject: [
            "manifest": Data([1, 2, 3]).base64EncodedString(), "queueSigningKey": queueSigning.base64EncodedString(),
        ])
    }
}
