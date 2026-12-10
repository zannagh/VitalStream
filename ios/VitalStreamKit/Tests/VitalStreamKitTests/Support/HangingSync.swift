import Foundation
@testable import VitalStreamKit

/// A sync whose runs never return while it hangs, whatever is cancelled: an await that never resumes.
final class HangingSync: SyncRunning {
    private struct State {
        var runs = 0
        var hangs = false
        var hung: [OneReply<Void>] = []
    }

    let activity = SyncActivity()
    private let state = Locked(State())

    var runs: Int { state.withLock { $0.runs } }

    func hang() { state.withLock { $0.hangs = true } }
    func unhang() { state.withLock { $0.hangs = false } }

    func resumeHung() {
        state.withLock { $0.hung }.forEach { $0.finish(.success(())) }
    }

    func waitForRuns(_ count: Int) async {
        while runs < count {
            await Task.yield()
        }
    }

    func run(_ scope: SyncScope) async throws -> SyncReport {
        let reply: OneReply<Void>? = state.withLock { state in
            state.runs += 1
            guard state.hangs else {
                return nil
            }
            let reply = OneReply<Void>()
            state.hung.append(reply)
            return reply
        }
        try await reply?.value()
        return SyncReport()
    }

    func confirm(_ change: KeyChange) async throws {}

    func clearPause() {}

    func savedState() -> SyncState? { nil }

    func lastSeen() -> [String: Date] { [:] }
}
