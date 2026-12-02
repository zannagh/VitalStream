import SwiftUI
import VitalStreamKit

/// The settings screen with made-up values and no actions that reach anything.
struct DemoSettingsView: View {
    var body: some View {
        Form {
            ServerSettingsSection(
                host: DemoData.server, fullURL: "https://\(DemoData.server)",
                identityKeyFingerprint: "demo demo demo demo demo demo")
            HealthPermissionSection(
                groups: DemoData.groups.map { HealthGroupSummary(group: $0.name, types: $0.types, asked: $0.types) },
                openSettings: nil)
            BackgroundSection(status: BackgroundStatus(refreshAllowed: true, lowPowerMode: false, nextRun: nil))
            AboutSection()
        }
        .privacyCover()
        .navigationTitle("Settings")
    }
}
