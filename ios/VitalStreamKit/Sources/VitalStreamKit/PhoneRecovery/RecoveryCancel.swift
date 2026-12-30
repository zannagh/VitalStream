/// How cancelling a sent recovery ended (`PairingStore.cancelRecovery`).
public enum RecoveryCancel: Equatable, Sendable {
    /// The server withdrew the request; the signed change was archived and the owner can start again. It still counts as
    /// possibly sent (`RecoveryLeaveCase`).
    case withdrawn
    /// The server had carried the recovery out already: this iPhone holds the account's keys.
    case carriedOut
    /// The server says nothing waits (404), which proves nothing: it may have forgotten, or be another server. The signed
    /// change and its keys stay.
    case notWaiting
}
