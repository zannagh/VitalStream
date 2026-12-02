import SwiftUI
import VitalStreamKit

/// What went wrong on this screen, if anything.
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
