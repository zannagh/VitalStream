import SwiftUI
import VitalStreamKit

struct SyncPill: View {
    let summary: SyncSummary

    var body: some View {
        StatusChip(text: summary.label, symbol: symbol, tint: color)
            .accessibilityLabel("Sync status: \(summary.label)")
            .accessibilityAddTraits(.updatesFrequently)
    }

    private var color: Color {
        switch summary.tone {
        case .ok: .green
        case .info: .blue
        case .warn: .orange
        case .error: .red
        }
    }

    private var symbol: String {
        switch summary.tone {
        case .ok: "checkmark.circle.fill"
        case .info: "arrow.triangle.2.circlepath"
        case .warn: "clock.fill"
        case .error: "exclamationmark.octagon.fill"
        }
    }
}
