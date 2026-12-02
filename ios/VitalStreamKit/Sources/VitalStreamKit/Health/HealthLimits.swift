/// How long one HealthKit read may take before it is stopped.
public enum HealthLimits {
    public static let query: Duration = .seconds(60)
    /// One heartbeat series or route. One that takes longer is deferred, as a short one is.
    static let series: Duration = .seconds(15)
    /// One read for the diagnostics screen, and counting one type in all.
    static let inventory: Duration = .seconds(20)
    static let count: Duration = .seconds(180)
    static let requestStatus: Duration = .seconds(10)
    /// Reads of this many types may time out in one sync; then Health is not answering and the sync ends.
    static let timeoutsPerSync = 3
}
