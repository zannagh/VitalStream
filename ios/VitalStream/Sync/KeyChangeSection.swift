import SwiftUI
import VitalStreamKit

/// Both identity keys side by side, and "this was me".
struct KeyChangeSection: View {
    let change: KeyChange
    let confirm: () -> Void

    var body: some View {
        Section("Your server's keys changed") {
            fingerprint("Pinned until now", change.pinnedFingerprint)
            fingerprint("New", change.newFingerprint)
            Button("This was me", action: confirm)
            Text("If you did not replace your keys because one may have leaked, do not confirm. Unpair instead.")
                .font(.footnote)
        }
    }

    private func fingerprint(_ title: String, _ value: Data) -> some View {
        VStack(alignment: .leading) {
            Text(title).font(.caption).foregroundStyle(.secondary)
            Text((try? FingerprintWords.words(for: value))?.joined(separator: " ") ?? "unreadable")
                .font(.body.monospaced())
        }
    }
}
