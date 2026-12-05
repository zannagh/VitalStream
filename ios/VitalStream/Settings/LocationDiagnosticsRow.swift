import SwiftUI

/// Minutes recorded at high accuracy today and the battery around the last session, from the engine and MetricKit.
/// Shown only here; never uploaded.
struct LocationDiagnosticsRow: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Today: \(AppServices.shared.context.locationMinutesToday) min of activity recording.")
            if let start = ContextSettings.diagnostics.batteryAtStart {
                let stop = ContextSettings.diagnostics.batteryAtStop.map { " → \(Self.percent($0))" } ?? ", still running"
                Text("Last session: battery \(Self.percent(start))\(stop).")
            }
            if let metric = ContextSettings.diagnostics.metric {
                Text("iOS counted \(Int(metric.minutes)) min at high accuracy (report of \(metric.day.formatted(date: .abbreviated, time: .omitted))).")
            }
            Text("Diagnostics stay on this iPhone.")
        }
        .font(.footnote).foregroundStyle(.secondary)
    }

    private static func percent(_ level: Double) -> String {
        "\(Int((level * 100).rounded())) %"
    }
}
