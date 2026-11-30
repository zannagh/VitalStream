/// Device-owner authentication (Face ID, Touch ID or the passcode).
@MainActor
public protocol OwnerAuthenticating: AnyObject, Sendable {
    func authenticate(reason: String) async -> Bool
}
