import SwiftUI
import VitalStreamKit

/// One type on the diagnostics screen.
struct TypeDiagnosticsRow: View {
    let row: TypeDiagnostics

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(Self.shortName(row.type)).font(.headline)
            line("Group", row.group ?? "Not mapped")
            line("Read access", row.request.rawValue)
            line("In Health", row.healthCount.map(String.init) ?? "Not counted")
            if let range = row.range {
                line("First – last", "\(range.lowerBound.formatted(date: .abbreviated, time: .omitted)) – "
                    + range.upperBound.formatted(date: .abbreviated, time: .omitted))
            }
            line("Uploaded and acknowledged", String(row.acknowledged))
            line("Anchor", row.anchor.rawValue)
            if let error = row.lastError {
                Text(error).font(.footnote).foregroundStyle(.red)
            }
        }
    }

    private func line(_ label: String, _ value: String) -> some View {
        LabeledContent(label, value: value).font(.footnote)
    }

    static func shortName(_ type: String) -> String {
        type.replacingOccurrences(
            of: "^HK(Quantity|Category)TypeIdentifier|^HK|TypeIdentifier$", with: "", options: .regularExpression)
    }
}
