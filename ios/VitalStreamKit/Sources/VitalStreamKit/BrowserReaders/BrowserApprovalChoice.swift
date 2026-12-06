import Foundation

/// What the owner chooses on the approval screen: the groups (location and routes start unticked and are ticked one by
/// one) and how long the browser may read (30 days unless changed, at most 90).
public struct BrowserApprovalChoice: Equatable, Sendable {
    public static let defaultDays = 30
    public static let maxDays = 90
    public static let offByDefault: Set<String> = ["location", "routes"]

    public var groups: Set<String>
    public var days: Int {
        didSet { days = min(max(days, 1), Self.maxDays) }
    }

    public init(groups: Set<String>, days: Int = Self.defaultDays) {
        self.groups = groups
        self.days = min(max(days, 1), Self.maxDays)
    }

    /// Every group the manifest lists, without location and routes.
    public static func initial(listing listed: [ManifestGroupKey]) -> BrowserApprovalChoice {
        BrowserApprovalChoice(groups: Set(listed.map(\.group)).subtracting(offByDefault))
    }
}
