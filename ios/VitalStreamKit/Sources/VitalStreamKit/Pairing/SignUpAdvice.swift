import Foundation

/// What "New here? Create an account" tells the person about the chosen server. Accounts are always made on the server's
/// web page, because passkeys are made there; the app then scans the setup code it shows.
public enum SignUpAdvice: Equatable, Sendable {
    /// No VitalStream server answered.
    case noServer
    /// This app is older than the server works with; `minApp` is the oldest version that does.
    case updateNeeded(minApp: String)
    /// Accounts need an invite code from the owner; the sign-up page is where it is typed.
    case inviteOnly(signUpPage: URL)
    /// Anyone can create an account on the sign-up page.
    case open(signUpPage: URL)

    /// The same text as on the web's sign-in page.
    public static let inviteOnlyText = "This server is invite-only. Ask its owner for an invite code, or run your own "
        + "VitalStream server: github.com/zannagh/VitalStream."
    public static let source = URL(string: "https://github.com/zannagh/VitalStream")!

    public init(_ info: InstanceInfo?, server: ServerAddress, appVersion: String) {
        guard let info else {
            self = .noServer
            return
        }
        if info.needsUpdate(appVersion: appVersion) {
            self = .updateNeeded(minApp: info.minApp)
            return
        }
        let page = Self.signUpPage(on: server)
        self = info.signUp == .open ? .open(signUpPage: page) : .inviteOnly(signUpPage: page)
    }

    /// The web's sign-in page, at its sign-up part.
    public static func signUpPage(on server: ServerAddress) -> URL {
        URL(string: server.origin + "/signin#signup")!
    }

    /// The paired server's page for confirming and scheduling account deletion.
    public static func deleteAccountPage(on server: ServerAddress) -> URL {
        URL(string: server.origin + "/security/delete")!
    }
}
