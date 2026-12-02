import SwiftUI
import VitalStreamKit

/// The version. The privacy texts follow here once they are final; until then nothing placeholder is shown.
struct AboutSection: View {
    var body: some View {
        Section {
            Text("Version \(AppInfo.version) (\(AppInfo.build)) · suite \(VS1.name)")
                .font(.footnote.monospaced())
                .foregroundStyle(.secondary)
        } header: {
            Label("About", systemImage: "info.circle")
        }
    }
}
