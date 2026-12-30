import Observation

/// The one lock around everything that moves a recovery on: a look, a request, a takeover, a cancel, and leaving. Whatever
/// comes while another step runs waits its turn, in order; leaving does not wait, it is refused (`isTaken`).
@MainActor
@Observable
final class RecoveryTurns {
    private(set) var isTaken = false
    @ObservationIgnored private(set) var waiting: [CheckedContinuation<Void, Never>] = []

    func run<Result>(_ body: @MainActor () async throws -> Result) async rethrows -> Result {
        if isTaken {
            await withCheckedContinuation { waiting.append($0) }
        } else {
            isTaken = true
        }
        defer { next() }
        return try await body()
    }

    // The turn is handed over without being free in between.
    private func next() {
        if waiting.isEmpty {
            isTaken = false
        } else {
            waiting.removeFirst().resume()
        }
    }
}
