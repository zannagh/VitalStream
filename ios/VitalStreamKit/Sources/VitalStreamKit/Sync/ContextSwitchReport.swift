import Foundation

/// The account's context switch as one run read it from the verified manifest. It takes effect only through `apply`,
/// so a report that arrives late cannot undo what a newer run found.
public final class ContextSwitchReport: @unchecked Sendable {
    public let allowed: Bool
    private let lease: RunLease
    private let token: UUID
    /// Read and written only under the lease's lock.
    private var isClosed = false

    init(allowed: Bool, lease: RunLease, token: UUID) {
        self.allowed = allowed
        self.lease = lease
        self.token = token
    }

    /// Runs `change` only while the reporting run is the current one and still waits for this report. No newer run can
    /// begin while it runs; it must not call back into the sync.
    public func apply(_ change: () -> Void) {
        lease.ifHolding(token) {
            if !isClosed {
                change()
            }
        }
    }

    /// The run goes on without this report.
    func close() {
        lease.exclusively { isClosed = true }
    }
}
