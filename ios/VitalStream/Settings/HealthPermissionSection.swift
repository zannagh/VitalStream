import SwiftUI
import VitalStreamKit

/// Which groups and types sync, and whether the app asked Health for them. iOS does not tell an app whether the
/// answer was yes: the Health app shows and changes that.
struct HealthPermissionSection: View {
    let groups: [HealthGroupSummary]
    let openSettings: () -> Void

    var body: some View {
        Section {
            ForEach(groups) { group in
                LabeledContent(group.group.capitalized) {
                    Text("\(group.types) types · \(group.state.rawValue.lowercased())")
                }
                .accessibilityElement(children: .combine)
            }
            Button("Change in Health", systemImage: "heart.text.square", action: openSettings)
        } header: {
            Label("Health types", systemImage: "heart.text.square")
        } footer: {
            Text("iOS never tells an app whether reading was allowed. Open Health, then Sharing, then Apps and VitalStream to see and change it.")
        }
    }
}
