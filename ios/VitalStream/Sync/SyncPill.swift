import SwiftUI
import VitalStreamKit

/// The sync status as a chip: the label in the colour and with the symbol of its tone.
struct SyncPill: View {
    let summary: SyncSummary

    var body: some View {
        let look = Self.look(for: summary.tone)
        StatusChip(text: summary.label, symbol: look.symbol, tint: look.tint)
            .accessibilityLabel("Sync status: \(summary.label)")
            .accessibilityAddTraits(.updatesFrequently)
    }

    static func look(for tone: SyncTone) -> (symbol: String, tint: Color) {
        switch tone {
        case .ok: ("checkmark.circle.fill", .green)
        case .info: ("arrow.triangle.2.circlepath", .blue)
        case .warn: ("clock.fill", .orange)
        case .error: ("exclamationmark.octagon.fill", .red)
        }
    }
}
