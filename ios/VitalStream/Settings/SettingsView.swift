import SwiftUI
import VitalStreamKit

/// Everything about this pairing and this iPhone's behaviour, in one place.
struct SettingsView: View {
    let record: PairingRecord

    @Environment(\.openURL) private var openURL
    @State private var groups: [HealthGroupSummary] = []
    @State private var background: BackgroundStatus?
    @State private var healthOpenFailed = false
    @State private var browserReaders: [BrowserReaderListing]?
    @State private var identityWords: String?

    var body: some View {
        Form {
            NoticeSection()
            ServerSettingsSection(
                host: record.server.host, fullURL: record.server.url.absoluteString,
                identityKeyFingerprint: identityWords)
            BrowserReadersSection(record: record, readers: $browserReaders)
            AppLockSection(lock: AppServices.shared.lock)
            HealthPermissionSection(groups: groups, openSettings: openHealth, openFailed: healthOpenFailed)
            MobileDataSection()
            RoutesSection()
            ContextDataSection(record: record)
            BackgroundSection(status: background)
            Section {
                NavigationLink {
                    SyncDiagnosticsView()
                } label: {
                    Label("Sync diagnostics", systemImage: "stethoscope")
                }
            }
            SetAsideSection(canContinue: false)
            AboutSection()
            DeleteAccountSection(server: record.server)
            UnpairSection(host: record.server.host)
        }
        .privacyCover()
        .navigationTitle("Settings")
        .task { identityWords = pinnedIdentityWords() }
        .task {
            let client = BrowserReaderClient(device: AppServices.shared.pairing.deviceSession)
            browserReaders = try? await client.list()
        }
        .task {
            background = await BackgroundStatus.current()
            let breadcrumb = AppServices.shared.breadcrumb
            breadcrumb.begin(.settings)
            defer { breadcrumb.end(.settings) }
            groups = await HealthGroupSummary.make(
                types: HealthTypeCatalog.names(optedIn: OptInStore.groups), inventory: AppServices.shared.healthInventory())
        }
    }

    private func pinnedIdentityWords() -> String? {
        guard let folder = try? PhoneKeysFolder.url() else { return nil }
        let words = try? AppServices.shared.pairing.phoneIdentityWords(
            record: record, slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        return words?.joined(separator: " ")
    }

    /// Opens the Health app. iOS has no public link to its sharing page, so the person goes on from there.
    private func openHealth() {
        healthOpenFailed = false
        guard let url = URL(string: "x-apple-health://") else {
            return
        }
        openURL(url) { accepted in
            healthOpenFailed = !accepted
        }
    }
}
