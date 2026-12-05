import Foundation

/// What the driver works with on the phone; fakes in tests.
@MainActor
public struct LocationRulesProviders {
    public let regions: any DepartureRegionMonitoring
    public let motion: any MotionActivityReading
    public let live: any LiveLocationUpdating
    public let ticks: any LocationRulesTicking

    public init(
        regions: any DepartureRegionMonitoring,
        motion: any MotionActivityReading,
        live: any LiveLocationUpdating,
        ticks: any LocationRulesTicking
    ) {
        self.regions = regions
        self.motion = motion
        self.live = live
        self.ticks = ticks
    }
}
