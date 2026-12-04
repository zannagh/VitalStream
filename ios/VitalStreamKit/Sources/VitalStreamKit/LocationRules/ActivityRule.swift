import Foundation

/// When one of `kinds` is under way, record with `accuracy` and `spacing`; stop after `stopAfterMinutes` without
/// motion; record at most `dailyCapMinutes` per local day. Custom rules come from these fixed choices only and
/// never ask for more than Detailed: spacing of at least 10 s and 15 m, and at most 180 minutes a day.
public struct ActivityRule: Codable, Equatable, Sendable {
    public static let stopAfterRange = 1...30
    public static let dailyCapRange = 1...180
    static let footAndBike: Set<ActivityKind> = [.walking, .running, .cycling]
    static let presetStopAfterMinutes = 5

    public let kinds: Set<ActivityKind>
    public let accuracy: TrackingAccuracy
    public let spacing: TrackingSpacing
    public let stopAfterMinutes: Int
    public let dailyCapMinutes: Int

    public init(
        kinds: Set<ActivityKind>,
        accuracy: TrackingAccuracy,
        spacing: TrackingSpacing,
        stopAfterMinutes: Int,
        dailyCapMinutes: Int
    ) throws(LocationRuleSettingsError) {
        self.init(
            presetKinds: kinds, accuracy: accuracy, spacing: spacing, stopAfterMinutes: stopAfterMinutes,
            dailyCapMinutes: dailyCapMinutes)
        try validate()
    }

    /// For the fixed presets, whose values are known to be valid.
    init(presetKinds: Set<ActivityKind>, accuracy: TrackingAccuracy, spacing: TrackingSpacing, stopAfterMinutes: Int, dailyCapMinutes: Int) {
        kinds = presetKinds
        self.accuracy = accuracy
        self.spacing = spacing
        self.stopAfterMinutes = stopAfterMinutes
        self.dailyCapMinutes = dailyCapMinutes
    }

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        try self.init(
            kinds: values.decode(Set<ActivityKind>.self, forKey: .kinds),
            accuracy: values.decode(TrackingAccuracy.self, forKey: .accuracy),
            spacing: values.decode(TrackingSpacing.self, forKey: .spacing),
            stopAfterMinutes: values.decode(Int.self, forKey: .stopAfterMinutes),
            dailyCapMinutes: values.decode(Int.self, forKey: .dailyCapMinutes))
    }

    public func validate() throws(LocationRuleSettingsError) {
        guard !kinds.isEmpty else {
            throw .noActivity
        }
        guard Self.stopAfterRange.contains(stopAfterMinutes) else {
            throw .stopAfterOutOfRange(stopAfterMinutes)
        }
        guard Self.dailyCapRange.contains(dailyCapMinutes) else {
            throw .dailyCapOutOfRange(dailyCapMinutes)
        }
        guard spacing.isValid else {
            throw .spacingOutOfRange(spacing)
        }
    }

    /// The plan after `steps` relaxations: Detailed-like accuracy steps to the Balanced plan first; the last step
    /// is nil, which means only the Battery saver sources while the session stays open.
    public func plan(relaxedBy steps: Int) -> SessionPlan? {
        ladder.indices.contains(steps) ? ladder[steps] : nil
    }

    /// How many relaxations this rule allows before only the Battery saver sources run.
    public var maxRelaxation: Int {
        ladder.count
    }

    private var ladder: [SessionPlan] {
        let own = SessionPlan(accuracy: accuracy, spacing: spacing)
        guard accuracy == .tenMeters, let balanced = LocationPreset.balanced.rule else {
            return [own]
        }
        return [own, SessionPlan(accuracy: balanced.accuracy, spacing: balanced.spacing)]
    }
}
