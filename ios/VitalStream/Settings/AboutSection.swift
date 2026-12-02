import SwiftUI
import VitalStreamKit

/// Privacy text (placeholders until the final wording) and the version.
struct AboutSection: View {
    var body: some View {
        Section {
            Text("Placeholder: VitalStream sends your health data, end-to-end encrypted, only to the server you paired it with. The publisher runs no service, receives no health data and uses no analytics.")
                .font(.footnote)
            Text("Placeholder: you can unpair this iPhone at any time. Data already on your server stays there until you delete it on the server.")
                .font(.footnote)
        } header: {
            Label("Privacy", systemImage: "hand.raised")
        }
        Section {
            Text("Version \(AppInfo.version) (\(AppInfo.build)) · suite \(VS1.name)")
                .font(.footnote.monospaced())
                .foregroundStyle(.secondary)
        } header: {
            Label("About", systemImage: "info.circle")
        }
    }
}
