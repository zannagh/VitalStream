import SwiftUI
import VitalStreamKit

/// The demo's recent uploads: per type, how many records went to the server and when. Made up.
struct DemoUploadsSection: View {
    var body: some View {
        Section {
            ForEach(DemoData.uploads) { upload in
                let date = Date().addingTimeInterval(-Double(upload.minutesAgo) * 60)
                HStack {
                    Text(upload.name)
                    Spacer()
                    Text("\(upload.records) records, \(date, style: .relative)").foregroundStyle(.secondary)
                }
                .accessibilityElement(children: .combine)
            }
        } header: {
            Label("Recent uploads", systemImage: "arrow.up.circle")
        }
    }
}
