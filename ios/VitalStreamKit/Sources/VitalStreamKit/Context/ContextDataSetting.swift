import Foundation

/// Where the phone's "Record location and device events" switch stands, and what the settings offer next. Recording needs
/// the switch on and the account's newest manifest listing both context groups. On an account whose keys this phone holds,
/// only this phone can list them (Face ID); otherwise the server's web page turns the account on. Turning the switch off
/// stops recording on this phone only: the account keeps the groups, so readers and webhooks of them keep their grants.
public enum ContextDataSetting: Equatable, Sendable {
    /// The switch is off: nothing is recorded on this phone.
    case off
    /// On, and the account lists the groups: recording.
    case recording
    /// On, but the account does not list the groups yet, and this phone holds the keys: it may add them after Face ID.
    case needsAccountOnPhone
    /// On, but the account does not list the groups yet, and the server holds the keys: it is turned on on the web.
    case needsAccountOnWeb

    public init(isOn: Bool, accountAllows: Bool, holdsKeys: Bool) {
        switch (isOn, accountAllows) {
        case (false, _):
            self = .off
        case (true, true):
            self = .recording
        case (true, false):
            self = holdsKeys ? .needsAccountOnPhone : .needsAccountOnWeb
        }
    }
}
