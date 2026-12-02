import SwiftUI
import VitalStreamKit

struct NoticeSection: View {
    @Environment(PairingStore.self) private var pairing

    var body: some View {
        if let notice = pairing.notice {
            Section {
                Label(notice, systemImage: "exclamationmark.triangle.fill")
                    .foregroundStyle(.red)
                    .accessibilityLabel("Problem: \(notice)")
            }
        }
    }
}
