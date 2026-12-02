import SwiftUI
import VitalStreamKit

struct PairedView: View {
    let record: PairingRecord

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            WriteQueueSection(queue: AppServices.shared.writes)
            SyncSections(record: record)
            AppLockSection(lock: AppServices.shared.lock)
            Section("Paired with") {
                ServerIdentityView(host: record.server.host, fullURL: record.server.url.absoluteString)
            }
            if let words = try? FingerprintWords.words(for: record.identityKeyFingerprint) {
                Section("Pinned identity key") {
                    Text(words.joined(separator: " "))
                        .font(.body.monospaced())
                }
            }
            Section {
                Button("Change server", role: .destructive) {
                    Task { await pairing.changeServer() }
                }
                .disabled(pairing.isWorking)
            } footer: {
                Text("Unpairs this iPhone after Face ID or your passcode. You then pair again from the start.")
            }
            Section {
                Text("Suite \(VS1.name) · \(AppInfo.version) (\(AppInfo.build))")
                    .font(.footnote.monospaced())
                    .foregroundStyle(.secondary)
            }
        }
    }
}
