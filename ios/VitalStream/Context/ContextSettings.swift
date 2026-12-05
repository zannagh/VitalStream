import Foundation
import VitalStreamKit

/// What the owner chose on this iPhone for location and device data. Local only, never uploaded. Off until turned on,
/// and the server's account switch must be on as well (the server refuses the data otherwise).
enum ContextSettings {
    private static let enabledKey = "contextDataEnabled"
    private static let nameKey = "contextShowNetworkName"
    private static let accountKey = "contextAccountAllows"
    private static let chargingKey = "contextLastCharging"
    private static let rulesKey = "contextLocationRules"
    private static let regionKey = "contextRegionSet"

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

    /// How much the phone records. Battery saver until the owner picks another preset (the picker comes later); a
    /// stored value that does not decode counts as Battery saver.
    static var locationRules: LocationRuleSettings {
        get {
            UserDefaults.standard.data(forKey: rulesKey).flatMap { try? JSONDecoder().decode(LocationRuleSettings.self, from: $0) }
                ?? .default
        }
        set { UserDefaults.standard.set(try? JSONEncoder().encode(newValue), forKey: rulesKey) }
    }

    /// The diagnostics row's numbers; written only while recording, erased when it is turned off.
    static let diagnostics = LocationDiagnosticsStore(defaults: .standard, isRecording: { ContextSettings.isRecording })

    /// Whether a departure region may be set, by this run or an earlier one, so stopping knows to remove it.
    static var regionSet: Bool {
        get { UserDefaults.standard.bool(forKey: regionKey) }
        set { UserDefaults.standard.set(newValue, forKey: regionKey) }
    }

    /// Where the workout marks reader keeps its place; erased whenever recording goes off.
    static let workoutMarks = WorkoutMarkStore(defaults: .standard)

    /// Health read access includes workout routes also while context data is on and routes are not synced: a workout's
    /// start and end are recorded at its route's first and last point.
    static var healthOptIns: Set<String> {
        OptInStore.groups.union(isEnabled ? ["routes"] : [])
    }

    /// The charging state seen last, to notice a change that happened while the app was not running.
    static var lastCharging: Bool? {
        get { UserDefaults.standard.object(forKey: chargingKey) as? Bool }
        set { UserDefaults.standard.set(newValue, forKey: chargingKey) }
    }
}
