/// Why signing in to become the recovery device did not finish. `message` is what the screen shows; nil means the person
/// closed the system's sheet and needs to hear nothing.
public enum LoginError: Error, Equatable, Sendable {
    case cancelled
    case authorizationFailed
    /// The Apple ID is not linked to an account. Nothing is created for it.
    case appleNotLinked
    /// This server does not offer this way of signing in.
    case signInNotOffered
    case passkeyUnavailable
    case signInRefused
    case rateLimited
    case busy
    case sessionEnded
    /// The server asked for a passkey of another site than its own.
    case serverMismatch
    /// The account already has a recovery device: it is removed on the web, or ends after a week.
    case recoveryDeviceInUse
    /// The account's keys are on the server, not on an iPhone: there is nothing to recover.
    case keysNotOnAPhone
    case unreachable
    case unexpected(Int)

    public var message: String? {
        switch self {
        case .cancelled: nil
        case .authorizationFailed: "Signing in did not finish. Try again."
        case .appleNotLinked:
            "This Apple ID is not linked to an account on this server. Link it on the server's web page first."
        case .signInNotOffered: "This server does not offer this way of signing in."
        case .passkeyUnavailable:
            "No passkey could be used. This server may not be set up for passkeys in the app; scan the QR code instead."
        case .signInRefused: "The server did not accept this sign-in."
        case .rateLimited: "Too many attempts. Wait 15 minutes and try again."
        case .busy: "The server is busy. Try again in a moment."
        case .sessionEnded: "The sign-in ended. Sign in again."
        case .serverMismatch: "The server answered with another address. Signing in was stopped."
        case .keysNotOnAPhone: "This account's keys are on the server, not on an iPhone. Pair with the QR code on its web page instead."
        case .recoveryDeviceInUse:
            "Another phone is already set up to recover this account. Remove it on the server's web page (Security, "
                + "Freeze the phone keys), or wait a week."
        case .unreachable: "Could not reach the server. Check the address and your connection."
        case .unexpected: "The server answered in a way the app does not understand."
        }
    }
}
