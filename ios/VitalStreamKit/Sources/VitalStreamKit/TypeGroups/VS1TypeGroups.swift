import Foundation

/// The VS1 map from HealthKit type identifier to key group. A sample can only be sealed or opened with a data key of
/// its type's group; types not listed are refused. The bundled JSON is a byte-for-byte copy of the server's
/// `src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json`, and a test fails when the two drift apart.
public enum VS1TypeGroups {
    private struct File: Decodable {
        let groups: [String: [String]]
    }

    private struct Map: Sendable {
        let groupByType: [String: String]
        let groups: Set<String>
    }

    private static let map: Map = load()

    /// Every group name.
    public static var groups: Set<String> {
        map.groups
    }

    /// Every type identifier in the map.
    public static var types: [String] {
        map.groupByType.keys.sorted()
    }

    /// The group of `type`, or nil for a type VS1 does not know.
    public static func group(of type: String) -> String? {
        map.groupByType[type]
    }

    /// The bundled JSON file.
    static var bundledFile: URL? {
        Bundle.module.url(forResource: "vs1-type-groups", withExtension: "json")
    }

    private static func load() -> Map {
        guard let url = bundledFile,
              let data = try? Data(contentsOf: url),
              let file = try? JSONDecoder().decode(File.self, from: data)
        else {
            preconditionFailure("The VS1 type-group map is missing from the bundle.")
        }
        var groupByType: [String: String] = [:]
        for (group, types) in file.groups {
            for type in types {
                precondition(groupByType.updateValue(group, forKey: type) == nil, "A sample type is in two groups.")
            }
        }
        return Map(groupByType: groupByType, groups: Set(file.groups.keys))
    }
}
