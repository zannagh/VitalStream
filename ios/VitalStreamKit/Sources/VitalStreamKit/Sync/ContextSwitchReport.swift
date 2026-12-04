import Foundation

/// The account's context switch as one run read it from the verified manifest. It takes effect only through `apply`,
/// so a report that arrives late cannot undo what a newer run found.
public final class ContextSwitchReport: @unchecked Sendable {
    public let allowed: Bool
    private let lease: RunLease
    private let token: UUID
    private let isPaired: @Sendable () -> Bool
    /// Read and written only under the lease's lock.
    private var isClosed = false

    init(allowed: Bool, lease: RunLease, token: UUID, isPaired: @escaping @Sendable () -> Bool) {
        self.allowed = allowed
        self.lease = lease
        self.token = token
        self.isPaired = isPaired
    }

    /// Applies the report in two steps. An "off" is stored at once, on the calling thread (`storeOff`), so a busy main
    /// thread cannot make it miss the run's wait; an "on" is stored on the main actor (`storeOn`). Then `matchStored`
    /// brings what records in line with what is stored. It runs however late, so it must only follow the stored switch.
    public func apply(
        storeOff: () -> Void, storeOn: @escaping @MainActor @Sendable () -> Void,
        matchStored: @escaping @MainActor @Sendable () -> Void
    ) async {
        if !allowed {
            apply(storeOff)
        }
        await MainActor.run {
            if allowed {
                apply { storeOn() }
            }
            matchStored()
        }
    }

    /// Runs `change` only while the reporting run is the current one, still waits for this report and its pairing is
    /// still the stored one. No newer run can begin while it runs; it must not call back into the sync.
    public func apply(_ change: () -> Void) {
        lease.ifHolding(token) {
            if !isClosed, isPaired() {
                change()
            }
        }
    }

    /// The run goes on without this report.
    func close() {
        lease.exclusively { isClosed = true }
    }
}
