import Foundation
import Observation

/// One data group and how many of its types the app asked Health about. iOS never says whether reading was allowed,
/// so the screen can say "asked", never "granted".
public struct HealthGroupSummary: Identifiable, Equatable, Sendable {
    public var id: String { group }
    public let group: String
    public let types: Int
    public let asked: Int

    public init(group: String, types: Int, asked: Int) {
        self.group = group
        self.types = types
        self.asked = asked
    }

    public var state: HealthRequestStatus {
        if asked == types {
            return .asked
        }
        return asked == 0 ? .notAsked : .unknown
    }

    /// The groups of `types`, sorted by name; a type the map does not list is left out.
    public static func make(types: [String], inventory: any HealthInventory) async -> [HealthGroupSummary] {
        var counts: [String: (types: Int, asked: Int)] = [:]
        for type in types {
            guard let group = VS1TypeGroups.group(of: type) else {
                continue
            }
            var entry = counts[group] ?? (0, 0)
            entry.types += 1
            if await inventory.requestStatus(of: type) == .asked {
                entry.asked += 1
            }
            counts[group] = entry
        }
        return counts.map { HealthGroupSummary(group: $0.key, types: $0.value.types, asked: $0.value.asked) }
            .sorted { $0.group < $1.group }
    }
}
