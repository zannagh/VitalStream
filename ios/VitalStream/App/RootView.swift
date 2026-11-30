import SwiftUI
import VitalStreamKit

/// The first screen until pairing exists: what the app is and which encryption suite it speaks.
struct RootView: View {
    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: "heart.text.square")
                .font(.system(size: 56))
                .foregroundStyle(.tint)
            Text("VitalStream")
                .font(.largeTitle.bold())
            Text("Not paired with a server yet.")
                .foregroundStyle(.secondary)
            Text("Suite \(VS1.name) · \(AppInfo.version) (\(AppInfo.build))")
                .font(.footnote.monospaced())
                .foregroundStyle(.secondary)
        }
        .padding()
    }
}

#Preview {
    RootView()
}
