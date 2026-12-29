import SwiftUI
import VitalStreamKit

/// The diagnostics screen with the demo's wake log and made-up counts per type.
struct DemoDiagnosticsView: View {
    let session: DemoSession
    var showsDemoNote = true

    var body: some View {
        List {
            if showsDemoNote {
                Section {
                    Text("Demo: the counts below are made up. A paired app counts what Health holds on this iPhone and never uploads these numbers.")
                        .font(.footnote)
                }
            }
            WakeLogSection(log: session.wakes)
            Section {
                ForEach(session.types) { row in
                    TypeDiagnosticsRow(row: row)
                }
            } header: {
                Label("Types VitalStream reads", systemImage: "list.bullet")
            }
        }
        .privacyCover()
        .navigationTitle("Sync diagnostics")
    }
}
