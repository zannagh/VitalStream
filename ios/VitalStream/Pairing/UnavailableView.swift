import SwiftUI
import VitalStreamKit

struct UnavailableView: View {
    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Button("Try again") {
                pairing.load()
            }
        }
    }
}
