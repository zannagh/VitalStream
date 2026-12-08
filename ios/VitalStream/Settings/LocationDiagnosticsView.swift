import SwiftUI
import VitalStreamKit

/// What the location rules did today: minutes of activity recording, the last session with the battery at its start
/// and stop, what the last wake decided and why, and the minutes iOS counted at high accuracy (MetricKit). Numbers
/// only, on this iPhone, never uploaded, erased when recording is turned off.
struct LocationDiagnosticsView: View {
    private let diagnostics = ContextSettings.diagnostics

    var body: some View {
        Form {
            Section {
                LabeledContent("Activity recording today", value: "\(AppServices.shared.context.locationMinutesToday) min")
                LabeledContent("Location detail", value: LocationRulesRows.name(ContextSettings.locationRules.preset))
            }
            Section("Last session") {
                if let start = diagnostics.sessionStart {
                    LabeledContent("Started", value: Self.moment(start, battery: diagnostics.batteryAtStart))
                    LabeledContent("Stopped", value: diagnostics.sessionStop.map { Self.moment($0, battery: diagnostics.batteryAtStop) } ?? "Still running")
                } else {
                    Text("No session since recording was turned on.")
                }
            }
            Section {
                if let check = diagnostics.lastCheck {
                    LabeledContent("When", value: check.time.formatted(date: .abbreviated, time: .shortened))
                    LabeledContent("Woken by", value: Self.wake(check.wake))
                    LabeledContent("Outcome", value: check.outcome.rawValue)
                    Text(SessionCheckText.explain(check)).font(.footnote).foregroundStyle(.secondary)
                } else {
                    Text("iOS has not woken the app for a move since recording was turned on.")
                }
            } header: {
                Text("Last wake")
            }
            if let metric = diagnostics.metric {
                Section("iOS") {
                    LabeledContent("High accuracy", value: "\(Int(metric.minutes)) min")
                    Text("MetricKit report of \(metric.day.formatted(date: .abbreviated, time: .omitted)).")
                        .font(.footnote).foregroundStyle(.secondary)
                }
            }
            Section {
                Text("Diagnostics stay on this iPhone and are never uploaded.").font(.footnote).foregroundStyle(.secondary)
            }
        }
        .navigationTitle("Location diagnostics")
    }

    private static func moment(_ time: Date, battery: Double?) -> String {
        let clock = time.formatted(date: .abbreviated, time: .shortened)
        return battery.map { "\(clock), battery \(Int(($0 * 100).rounded())) %" } ?? clock
    }

    private static func wake(_ reason: WakeReason) -> String {
        switch reason {
        case .regionExit: "Leaving the departure area"
        case .visitDeparture: "Leaving a place (visit)"
        case .significantChange: "A significant move"
        }
    }
}
