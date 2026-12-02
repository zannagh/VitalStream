import SwiftUI

/// The host in large type with the full URL under it.
struct ServerIdentityView: View {
    let host: String
    let fullURL: String

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(host)
                .font(.title.bold())
                .textSelection(.enabled)
            Text(fullURL)
                .font(.footnote.monospaced())
                .foregroundStyle(.secondary)
                .textSelection(.enabled)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .combine)
    }
}
