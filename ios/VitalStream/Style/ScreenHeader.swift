import SwiftUI

/// The top of a pairing step: a symbol, what this step is, and one sentence about it. It sits in the form's first row,
/// without a background of its own, and reads as one element to VoiceOver.
struct ScreenHeader: View {
    let symbol: String
    let title: String
    let message: String

    var body: some View {
        VStack(spacing: 8) {
            Image(systemName: symbol)
                .font(.largeTitle)
                .imageScale(.large)
                .foregroundStyle(.tint)
                .accessibilityHidden(true)
            Text(title)
                .font(.title2.bold())
                .multilineTextAlignment(.center)
            Text(message)
                .font(.subheadline)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 8)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isHeader)
        .listRowBackground(Color.clear)
    }
}

#Preview("Header") {
    Form {
        Section {
            ScreenHeader(
                symbol: "server.rack", title: "Connect to your server",
                message: "VitalStream sends your health data, encrypted, to a server you run.")
        }
    }
}
