@testable import VitalStreamKit

/// Background time as `SyncWakes` asks for it: counts the holds and what was given back (once per hold, as
/// `UIApplication.endBackgroundTask` may be called only once), and runs out on demand.
@MainActor
final class HeldTime {
    private(set) var holds = 0
    private(set) var givenBack = 0
    private var onExpiry: (@MainActor () -> Void)?
    private var ended = true

    var hold: SyncWakes.HoldTime {
        { [self] expiry in
            holds += 1
            onExpiry = expiry
            ended = false
            return { [self] in giveBack() }
        }
    }

    /// iOS's expiry handler: the wake is told, then the time is given back.
    func expire() {
        onExpiry?()
        giveBack()
    }

    private func giveBack() {
        guard !ended else {
            return
        }
        ended = true
        givenBack += 1
    }
}
