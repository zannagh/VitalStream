import Foundation

/// One data group and how many of its types the app asked Health about. iOS never says whether reading was allowed,
/// so the screen can say "asked", never "granted".
public struct HealthGroupSummary: Identifiable, Equatable, Sendable {
    public enum State: String, Sendable {
        case asked = "Asked"
        case partlyAsked = "Partly asked"
        case notAsked = "Not asked yet"
        /// Health did not answer for at least one type.
        case unknown = "Unknown"
    }

    public var id: String { group }
    public let group: String
    public let types: Int
    public let asked: Int
    public let notAsked: Int

    public init(group: String, types: Int, asked: Int, notAsked: Int = 0) {
        self.group = group
        self.types = types
        self.asked = asked
        self.notAsked = notAsked
    }

    /// Types Health gave no answer for.
    public var unknown: Int {
        types - asked - notAsked
    }

    public var state: State {
        if unknown > 0 {
            return .unknown
        }
        if asked == types {
            return .asked
        }
        return asked == 0 ? .notAsked : .partlyAsked
    }

    /// The groups of `types`, sorted by name; a type the map does not list is left out.
    public static func make(types: [String], inventory: any HealthInventory) async -> [HealthGroupSummary] {
        var counts: [String: (types: Int, asked: Int, notAsked: Int)] = [:]
        for type in types {
            guard let group = VS1TypeGroups.group(of: type) else {
                continue
            }
            var entry = counts[group] ?? (0, 0, 0)
            entry.types += 1
            switch await inventory.requestStatus(of: type) {
            case .asked: entry.asked += 1
            case .notAsked: entry.notAsked += 1
            case .unknown: break
            }
            counts[group] = entry
        }
        return counts.map {
            HealthGroupSummary(group: $0.key, types: $0.value.types, asked: $0.value.asked, notAsked: $0.value.notAsked)
        }
        .sorted { $0.group < $1.group }
    }
}
