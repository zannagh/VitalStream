import SwiftUI
import VitalStreamKit

/// The settings screen with made-up values. Its one action that reaches anything is Health's read-access sheet.
struct DemoSettingsView: View {
    let health: DemoHealth

    @State private var groups: [HealthGroupSummary] = []
    @State private var isAsking = false

    var body: some View {
        Form {
            ServerSettingsSection(
                host: DemoData.serverName, fullURL: "https://\(DemoData.server)",
                identityKeyFingerprint: "demo demo demo demo demo demo")
            HealthPermissionSection(groups: groups, openSettings: nil)
            Section {
                Button("Allow access to Health", systemImage: "heart.text.square") {
                    Task {
                        isAsking = true
                        await health.ask()
                        groups = await health.groups()
                        isAsking = false
                    }
                }
                .disabled(isAsking)
            } footer: {
                Text("Shows the system's list of the types VitalStream reads. In the demo nothing read is uploaded.")
            }
            BackgroundSection(status: BackgroundStatus(refreshAllowed: true, lowPowerMode: false, nextRun: nil))
            AboutSection()
        }
        .privacyCover()
        .navigationTitle("Settings")
        .task { groups = await health.groups() }
    }
}
