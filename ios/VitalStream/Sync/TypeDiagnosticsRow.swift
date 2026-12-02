import SwiftUI
import VitalStreamKit

/// One type on the diagnostics screen.
struct TypeDiagnosticsRow: View {
    let row: TypeDiagnostics

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(alignment: .firstTextBaseline) {
                Text(Self.shortName(row.type)).font(.headline)
                Spacer(minLength: 8)
                if row.lastError != nil {
                    StatusChip(text: "Error", symbol: "exclamationmark.triangle.fill", tint: .red)
                }
            }
            line("Group", row.group ?? "Not mapped")
            line("Read access", row.request.rawValue)
            line("In Health", count)
            if let error = row.countError {
                Text(error).font(.footnote).foregroundStyle(.orange)
            }
            if let range = row.range {
                line("First – last", "\(range.lowerBound.formatted(date: .abbreviated, time: .omitted)) – "
                    + range.upperBound.formatted(date: .abbreviated, time: .omitted))
            }
            line("Uploaded and acknowledged", String(row.acknowledged))
            line("Anchor", row.anchor.rawValue)
            if let error = row.lastError {
                Label(error, systemImage: "exclamationmark.triangle")
                    .font(.footnote)
                    .foregroundStyle(.red)
            }
        }
        .padding(.vertical, 4)
        .accessibilityElement(children: .combine)
    }

    private var count: String {
        guard let count = row.healthCount else {
            return row.isCounting ? "Counting…" : "Not counted"
        }
        if row.isCounting {
            return "\(count) so far"
        }
        return row.countError == nil ? String(count) : "At least \(count)"
    }

    private func line(_ label: String, _ value: String) -> some View {
        LabeledContent(label, value: value)
            .font(.footnote)
    }

    static func shortName(_ type: String) -> String {
        type.replacingOccurrences(
            of: "^HK(Quantity|Category)TypeIdentifier|^HK|TypeIdentifier$", with: "", options: .regularExpression)
    }
}
