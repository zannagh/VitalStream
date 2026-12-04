import Foundation

/// What the phone knows about the time when it signs.
struct SigningClock: Sendable {
    let now: Date
    /// The server's time, if it gave one.
    let server: Date?
    let confirmation: OwnerTimeConfirmation?

    init(now: Date, server: Date?, confirmation: OwnerTimeConfirmation? = nil) {
        self.now = now
        self.server = server
        self.confirmation = confirmation
    }

    var nowMs: Int64 {
        Self.milliseconds(now) ?? 0
    }

    var serverMs: Int64? {
        server.flatMap(Self.milliseconds)
    }

    /// Nil for a date outside the range of milliseconds, which would otherwise trap.
    private static func milliseconds(_ date: Date) -> Int64? {
        Int64(exactly: (date.timeIntervalSince1970 * 1000).rounded(.down))
    }
}
