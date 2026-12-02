import SwiftUI

// Renders the status chips to PNG with ImageRenderer, no simulator. Built as a Mac Catalyst binary (see
// chip-snapshots.sh). ImageRenderer ignores Dynamic Type on Catalyst and cannot draw a List, so two stand-ins:
// the chips in plain rows at iPhone width, and the same chips squeezed to 150 pt, which forces the wrapping that
// the largest accessibility sizes cause.
// Usage: chip-snapshots <output directory> <label>

struct ChipRows: View {
    let width: CGFloat

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            StatusChip(text: "Syncing", symbol: "arrow.triangle.2.circlepath", tint: .blue)
            StatusChip(text: "Up to date", symbol: "checkmark.circle.fill", tint: .green)
            StatusChip(text: "Sync stopped, retrying later", symbol: "exclamationmark.octagon.fill", tint: .red)
            HStack {
                Text("Heart rate")
                Spacer(minLength: 4)
                FreshnessChip(date: .now.addingTimeInterval(-3_600))
            }
            // A row with spare height around it: the chip must not stretch into it.
            StatusChip(text: "Waiting", symbol: "clock.fill", tint: .orange)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
                .frame(height: 90)
                .border(Color.gray.opacity(0.4))
        }
        .padding(16)
        .frame(width: width, alignment: .leading)
        .background(Color(white: 0.95))
    }
}

@MainActor
func render(width: CGFloat, to path: String) {
    let renderer = ImageRenderer(content: ChipRows(width: width))
    renderer.scale = 2
    if let data = renderer.uiImage?.pngData() {
        try? data.write(to: URL(fileURLWithPath: path))
    }
}

@main
struct ChipSnapshots {
    @MainActor static func main() {
        let dir = CommandLine.arguments[1]
        let label = CommandLine.arguments[2]
        render(width: 390, to: "\(dir)/chips-\(label)-default.png")
        render(width: 150, to: "\(dir)/chips-\(label)-narrow.png")
    }
}
