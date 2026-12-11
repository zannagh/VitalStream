import SwiftUI
import VitalStreamKit

/// Which groups and types sync, and whether the app asked Health for them. iOS does not tell an app whether the
/// answer was yes: the Health app shows and changes that.
struct HealthPermissionSection: View {
    let groups: [HealthGroupSummary]
    /// Nil in the demo, where there is no Health to open.
    let openSettings: (() -> Void)?
    var openFailed = false

    var body: some View {
        Section {
            ForEach(groups) { group in
                LabeledContent(group.group.capitalized) {
                    Text("\(group.types) types · \(group.state.rawValue.lowercased())")
                }
                .accessibilityElement(children: .combine)
            }
            if let openSettings {
                Button("Change in Health", systemImage: "heart.text.square", action: openSettings)
            }
            if openFailed {
                Label("The Health app could not be opened. Open it yourself, then Sharing, Apps and VitalStream.",
                      systemImage: "exclamationmark.triangle.fill")
                    .font(.footnote)
            }
        } header: {
            Label("Health types", systemImage: "heart.text.square")
        } footer: {
            Text(openSettings == nil
                ? "Demo: no health data is read or uploaded."
                : "iOS never tells an app whether reading was allowed. Open Health, then Sharing, then Apps and VitalStream to see and change it.")
        }
    }
}
