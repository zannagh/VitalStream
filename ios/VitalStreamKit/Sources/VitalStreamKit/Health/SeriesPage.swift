import Foundation

/// What reading the series of one page came to.
struct SeriesPage {
    private(set) var added: [HealthSample] = []
    /// Series left out, to be read again later.
    private(set) var deferred: [UUID] = []
    private var timedOut = false

    mutating func add(_ records: [HealthSample]) {
        added += records
    }

    /// Health gave fewer points than the series holds.
    mutating func short(_ series: UUID) {
        deferred.append(series)
    }

    /// Health did not answer for the series in time.
    mutating func timedOut(_ series: UUID) {
        deferred.append(series)
        timedOut = true
    }

    /// Nothing was read and Health did not answer: more pages would most likely go the same way.
    var gotNoAnswer: Bool {
        added.isEmpty && timedOut
    }
}
