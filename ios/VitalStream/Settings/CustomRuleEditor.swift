import SwiftUI
import VitalStreamKit

/// The custom rule, from the fixed choices and within the engine's limits (never more than Detailed).
struct CustomRuleEditor: View {
    @State private var kinds: Set<ActivityKind>
    @State private var accuracy: TrackingAccuracy
    @State private var seconds: Int
    @State private var meters: Int
    @State private var stopAfter: Int
    @State private var cap: Int
    @State private var message: String?

    init() {
        let rule = ContextSettings.locationRules.customRule ?? LocationPreset.balanced.rule
        _kinds = State(initialValue: rule?.kinds ?? [.walking])
        _accuracy = State(initialValue: rule?.accuracy ?? .hundredMeters)
        _seconds = State(initialValue: rule?.spacing.seconds ?? 60)
        _meters = State(initialValue: rule?.spacing.meters ?? 100)
        _stopAfter = State(initialValue: rule?.stopAfterMinutes ?? 5)
        _cap = State(initialValue: rule?.dailyCapMinutes ?? 60)
    }

    var body: some View {
        Form {
            Section("When") {
                ForEach(ActivityKind.allCases, id: \.self) { kind in
                    Toggle(kind.rawValue.capitalized, isOn: Binding(
                        get: { kinds.contains(kind) },
                        set: { on in if on { kinds.insert(kind) } else { kinds.remove(kind) } }))
                }
                Text("Counts only when iOS is at least fairly sure. Driving is off unless you turn it on here.")
                    .font(.footnote).foregroundStyle(.secondary)
            }
            Section("Then") {
                Picker("Accuracy", selection: $accuracy) {
                    Text("10 m").tag(TrackingAccuracy.tenMeters)
                    Text("100 m").tag(TrackingAccuracy.hundredMeters)
                    Text("1 km").tag(TrackingAccuracy.kilometer)
                }
                Stepper("A point every \(seconds) s", value: $seconds, in: TrackingSpacing.secondsRange, step: 5)
                Picker("or every", selection: $meters) {
                    ForEach(meterSteps, id: \.self) { value in
                        Text(value >= 1000 ? "\(value / 1000) km" : "\(value) m").tag(value)
                    }
                }
                Stepper("Stop after \(stopAfter) min without motion", value: $stopAfter, in: ActivityRule.stopAfterRange)
                Stepper("At most \(cap) min a day", value: $cap, in: ActivityRule.dailyCapRange, step: 5)
            }
            Section {
                Button("Use this rule", action: save)
                if let message {
                    Text(message).font(.footnote)
                }
            }
        }
        .navigationTitle("Custom rule")
    }

    // Sensible steps, and the rule's own value if it is none of them.
    private var meterSteps: [Int] {
        Set([15, 25, 50, 100, 250, 500, 1000, meters]).sorted()
    }

    private func save() {
        do throws(LocationRuleSettingsError) {
            let rule = try ActivityRule(
                kinds: kinds, accuracy: accuracy, spacing: TrackingSpacing(seconds: seconds, meters: meters),
                stopAfterMinutes: stopAfter, dailyCapMinutes: cap)
            ContextSettings.locationRules = try LocationRuleSettings(preset: ContextSettings.locationRules.preset, customRule: rule)
            AppServices.shared.context.locationRulesChanged()
            message = "Saved."
        } catch {
            message = error == .noActivity ? "Choose at least one activity." : "This rule is outside the limits."
        }
    }
}
