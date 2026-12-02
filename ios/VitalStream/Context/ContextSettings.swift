import Foundation

/// What the owner chose on this iPhone for location and device data. Local only, never uploaded. Off until turned on,
/// and the server's account switch must be on as well (the server refuses the data otherwise).
enum ContextSettings {
    private static let enabledKey = "contextDataEnabled"
    private static let nameKey = "contextShowNetworkName"
    private static let accountKey = "contextAccountAllows"
    private static let chargingKey = "contextLastCharging"

    static var isEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: enabledKey) }
        set { UserDefaults.standard.set(newValue, forKey: enabledKey) }
    }

    /// Whether the account's signed key list holds the location and device keys, as of the last verified one. False until
    /// a sync has seen it: nothing is recorded before the account has context data on.
    static var accountAllows: Bool {
        get { UserDefaults.standard.bool(forKey: accountKey) }
        set { UserDefaults.standard.set(newValue, forKey: accountKey) }
    }

    /// Recording needs both: the owner's choice here and the account's switch.
    static var isRecording: Bool {
        isEnabled && accountAllows
    }

    /// Whether a Wi-Fi network's name may be recorded (sealed, like everything else) instead of a hash of it.
    static var showsNetworkName: Bool {
        get { UserDefaults.standard.bool(forKey: nameKey) }
        set { UserDefaults.standard.set(newValue, forKey: nameKey) }
    }

    /// The charging state seen last, to notice a change that happened while the app was not running.
    static var lastCharging: Bool? {
        get { UserDefaults.standard.object(forKey: chargingKey) as? Bool }
        set { UserDefaults.standard.set(newValue, forKey: chargingKey) }
    }
}
