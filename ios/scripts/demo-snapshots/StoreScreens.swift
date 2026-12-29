import SwiftUI
import VitalStreamKit

enum StoreFixtures {
    static let server = "health.example.org"
    // The U is outside the recovery code alphabet. This fixed example cannot be used to recover an account.
    static let recoveryCode = "U7M2-8WC5-PA9R-4J6K-T3E7-X5FN-B8QV-Y2G4"
    static let identityWords = ["apricot", "pebble", "copper", "aloe", "atlas", "bamboo", "harbor", "willow"]
}

struct StoreKitView: View {
    var body: some View {
        Form {
            RecoveryKitSection(code: StoreFixtures.recoveryCode, words: StoreFixtures.identityWords, keyEpoch: 0, counter: 0)
        }
        .privacyCover()
        .navigationTitle("Recovery kit")
    }
}

struct StoreSettingsView: View {
    var body: some View {
        Form {
            ServerSettingsSection(
                host: StoreFixtures.server, fullURL: "https://\(StoreFixtures.server)",
                identityKeyFingerprint: StoreFixtures.identityWords.joined(separator: " "))
            HealthPermissionSection(groups: SnapshotState.healthGroups, openSettings: {})
            BackgroundSection(status: BackgroundStatus(refreshAllowed: true, lowPowerMode: false, nextRun: nil))
            AboutSection()
        }
        .navigationTitle("Settings")
        .navigationBarTitleDisplayMode(.inline)
    }
}
