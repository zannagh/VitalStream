import SwiftUI
import VitalStreamKit

struct SyncPill: View {
    let summary: SyncSummary

    var body: some View {
        Text(summary.label)
            .font(.subheadline.weight(.semibold))
            .foregroundStyle(color)
            .padding(.vertical, 6)
            .padding(.horizontal, 12)
            .background(color.opacity(0.15), in: .capsule)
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
}
