import Foundation

/// The opt-in data groups the owner turned on in Settings (see `HealthTypeCatalog.optInGroups`). On this iPhone only,
/// never uploaded; off until turned on.
enum OptInStore {
    private static let key = "optInGroups"

    static var groups: Set<String> {
        Set(UserDefaults.standard.stringArray(forKey: key) ?? [])
    }

    static func set(_ group: String, on: Bool) {
        var current = groups
        if on {
            current.insert(group)
        } else {
            current.remove(group)
        }
        UserDefaults.standard.set(current.sorted(), forKey: key)
    }
}
