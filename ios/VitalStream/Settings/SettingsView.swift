import SwiftUI
import VitalStreamKit

/// Everything about this pairing and this iPhone's behaviour, in one place.
struct SettingsView: View {
    let record: PairingRecord

    @Environment(\.openURL) private var openURL
    @State private var groups: [HealthGroupSummary] = []
    @State private var background: BackgroundStatus?

    var body: some View {
        Form {
            ServerSettingsSection(
                host: record.server.host, fullURL: record.server.url.absoluteString,
                identityKeyFingerprint: (try? FingerprintWords.words(for: record.identityKeyFingerprint))?
                    .joined(separator: " "))
            AppLockSection(lock: AppServices.shared.lock)
            HealthPermissionSection(groups: groups, openSettings: openHealth)
            BackgroundSection(status: background)
            Section {
                NavigationLink {
                    SyncDiagnosticsView()
                } label: {
                    Label("Sync diagnostics", systemImage: "stethoscope")
                }
            }
            AboutSection()
            UnpairSection()
        }
        .privacyCover()
        .navigationTitle("Settings")
        .task {
            background = await BackgroundStatus.current()
            groups = await HealthGroupSummary.make(
                types: HealthTypeCatalog.readable.keys.sorted(), inventory: AppServices.shared.healthInventory())
        }
    }

    /// The Health app's sharing page is not reachable by a public link; the app's own settings page is.
    private func openHealth() {
        if let url = URL(string: "x-apple-health://") {
            openURL(url)
        }
    }
}
