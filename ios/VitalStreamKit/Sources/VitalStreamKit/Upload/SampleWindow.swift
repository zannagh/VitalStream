import Foundation

/// Which samples a query reads, by start date. A sync reads the recent window of every type first, so recent data of
/// each type arrives early, and the history before it afterwards. The two never overlap.
public enum SampleWindow: Equatable, Sendable {
    /// Samples that start at the date or later.
    case startingFrom(Date)
    /// Samples that start before the date.
    case startingBefore(Date)
}
