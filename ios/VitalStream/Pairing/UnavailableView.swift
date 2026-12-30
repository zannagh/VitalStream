import SwiftUI
import VitalStreamKit

struct UnavailableView: View {
    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ContentUnavailableView {
                    Label("Nothing to show yet", systemImage: "exclamationmark.circle")
                } description: {
                    Text("VitalStream could not read its saved settings. Try again.")
                } actions: {
                    Button("Try again", systemImage: "arrow.clockwise") {
                        pairing.loadOnThisPhone()
                    }
                    .buttonStyle(.borderedProminent)
                }
                .listRowBackground(Color.clear)
            }
        }
    }
}
