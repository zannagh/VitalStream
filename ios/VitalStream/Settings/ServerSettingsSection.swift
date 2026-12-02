import SwiftUI
import VitalStreamKit

/// The paired server and its pinned identity key.
struct ServerSettingsSection: View {
    let host: String
    let fullURL: String
    let identityKeyFingerprint: String?

    var body: some View {
        Section {
            ServerIdentityView(host: host, fullURL: fullURL)
        } header: {
            Label("Paired with", systemImage: "checkmark.seal.fill")
        }
        if let words = identityKeyFingerprint {
            Section {
                Text(words).font(.body.monospaced())
            } header: {
                Label("Pinned identity key", systemImage: "key.fill")
            }
        }
    }
}
