import Foundation

/// What a new kit came to.
public enum PhoneKitRenewalOutcome: Equatable, Sendable {
    /// Taken: the new keys and kit are this phone's.
    case done
    /// Sent without the current code: the server carries it out at `dueAt` unless it is cancelled; the old kit works until then.
    case waiting(dueAt: Date?)
}
