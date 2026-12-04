import Foundation

/// The owner's choice. A custom rule may be kept while another preset is chosen; it runs only with `.custom`.
public struct LocationRuleSettings: Codable, Equatable, Sendable {
    public static let `default` = LocationRuleSettings(unchecked: .batterySaver, customRule: nil)

    public let preset: LocationPreset
    public let customRule: ActivityRule?

    public init(preset: LocationPreset, customRule: ActivityRule? = nil) throws(LocationRuleSettingsError) {
        self.init(unchecked: preset, customRule: customRule)
        try validate()
    }

    private init(unchecked preset: LocationPreset, customRule: ActivityRule?) {
        self.preset = preset
        self.customRule = customRule
    }

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        try self.init(
            preset: values.decode(LocationPreset.self, forKey: .preset),
            customRule: values.decodeIfPresent(ActivityRule.self, forKey: .customRule))
    }

    public func validate() throws(LocationRuleSettingsError) {
        if preset == .custom, customRule == nil {
            throw .customRuleMissing
        }
        try customRule?.validate()
    }

    /// The rule that runs, or nil for Battery saver.
    public var activeRule: ActivityRule? {
        preset == .custom ? customRule : preset.rule
    }
}
