import Foundation
@testable import VitalStreamKit

/// A sync that can be held open, and counts how many run at once.
final class StubSync: SyncRunning {
    private struct State {
        var runs = 0
        var running = 0
        var maxConcurrent = 0
        var held = false
        var failure: SyncStop?
        var confirmed: [KeyChange] = []
        var saved: SyncState?
        var pauseCleared = 0
        var scopes: [SyncScope] = []
        var uploads = 0
    }

    let activity = SyncActivity()
    private let state = Locked(State())

    var runs: Int { state.withLock { $0.runs } }
    var maxConcurrent: Int { state.withLock { $0.maxConcurrent } }
    var confirmed: [KeyChange] { state.withLock { $0.confirmed } }
    var pauseCleared: Int { state.withLock { $0.pauseCleared } }
    /// The scope of each run, in order.
    var scopes: [SyncScope] { state.withLock { $0.scopes } }

    /// What each run reports as uploaded from now on.
    func upload(_ count: Int) { state.withLock { $0.uploads = count } }

    func hold() { state.withLock { $0.held = true } }
    func release() { state.withLock { $0.held = false } }
    func fail(with stop: SyncStop?) { state.withLock { $0.failure = stop } }

    func completed(at date: Date) {
        var saved = SyncState(deviceId: UUID(), now: date)
        saved.lastCompleted = date
        let value = saved
        state.withLock { $0.saved = value }
    }

    func waitForRuns(_ count: Int) async {
        while runs < count {
            await Task.yield()
        }
    }

    func run(_ scope: SyncScope) async throws -> SyncReport {
        state.withLock {
            $0.scopes.append(scope)
            $0.runs += 1
            $0.running += 1
            $0.maxConcurrent = max($0.maxConcurrent, $0.running)
        }
        defer {
            state.withLock { $0.running -= 1 }
        }
        while state.withLock({ $0.held }) {
            await Task.yield()
        }
        try Task.checkCancellation()
        if let failure = state.withLock({ $0.failure }) {
            throw failure
        }
        return SyncReport(uploaded: state.withLock { $0.uploads })
    }

    func confirm(_ change: KeyChange) async throws {
        state.withLock { $0.confirmed.append(change) }
    }

    func clearPause() {
        state.withLock { $0.pauseCleared += 1 }
    }

    func lastSeen() -> [String: Date] {
        [:]
    }

    func savedState() -> SyncState? {
        state.withLock { $0.saved }
    }
}
