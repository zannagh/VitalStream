import Foundation
import MetricKit

/// Takes the minutes at high accuracy (best, best for navigation, ten metres) from MetricKit's daily report, for the
/// diagnostics row. Nothing of the report is kept or sent beyond that number.
final class LocationMetrics: NSObject, MXMetricManagerSubscriber, Sendable {
    static let shared = LocationMetrics()

    func didReceive(_ payloads: [MXMetricPayload]) {
        guard let payload = payloads.last(where: { $0.locationActivityMetrics != nil }),
              let location = payload.locationActivityMetrics else {
            return
        }
        let high = [
            location.cumulativeBestAccuracyTime, location.cumulativeBestAccuracyForNavigationTime,
            location.cumulativeNearestTenMetersAccuracyTime,
        ]
        let minutes = high.reduce(0) { $0 + $1.converted(to: .minutes).value }
        // Written only while recording is on, so a report arriving after it was turned off leaves nothing.
        ContextSettings.diagnostics.recordMetric(minutes: minutes, day: payload.timeStampEnd)
    }
}
