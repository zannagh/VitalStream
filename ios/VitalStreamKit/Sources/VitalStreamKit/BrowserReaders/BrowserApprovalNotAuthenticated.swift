/// The owner did not authenticate (Face ID, Touch ID or the passcode) right before signing: nothing was signed or sent.
public struct BrowserApprovalNotAuthenticated: Error, Equatable, Sendable {
    public init() {}
}
