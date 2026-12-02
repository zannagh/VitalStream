import SwiftUI

/// How long ago a type last delivered a sample: up to date within a day, behind within a week, stale after.
struct FreshnessChip: View {
    let date: Date

    var body: some View {
        // The age is worked out again every minute, so a chip left on screen does not go stale.
        TimelineView(.everyMinute) { context in
            switch context.date.timeIntervalSince(date) {
            case ..<86_400: StatusChip(text: "Up to date", symbol: "checkmark.circle.fill", tint: .green)
            case ..<604_800: StatusChip(text: "Behind", symbol: "clock.fill", tint: .orange)
            default: StatusChip(text: "Stale", symbol: "exclamationmark.triangle.fill", tint: .red)
            }
        }
    }
}

#Preview("Freshness") {
    VStack(alignment: .leading, spacing: 12) {
        FreshnessChip(date: .now.addingTimeInterval(-3_600))
        FreshnessChip(date: .now.addingTimeInterval(-3 * 86_400))
        FreshnessChip(date: .now.addingTimeInterval(-19 * 86_400))
    }
    .padding()
}
