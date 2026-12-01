import SwiftUI
import VitalStreamKit

/// Per type the app reads: what Health holds next to how far the sync got, and which other types hold data. Everything
/// here is read on this iPhone and never uploaded.
struct SyncDiagnosticsView: View {
    @State private var model = AppServices.shared.diagnostics()

    var body: some View {
        List {
            Section {
                Button("Count samples in Health") {
                    Task { await model.countAll() }
                }
                Button("Check Health types VitalStream does not read") {
                    Task { await model.checkUnmapped() }
                }
                if model.isWorking {
                    ProgressView()
                }
            } footer: {
                Text("Read on this iPhone only; nothing on this screen is uploaded. Uploaded counts are since the app started.")
            }
            unmapped
            Section("Types VitalStream reads") {
                ForEach(model.rows) { row in
                    TypeDiagnosticsRow(row: row)
                }
            }
        }
        .navigationTitle("Sync diagnostics")
        .task { await model.load() }
        .refreshable { model.refresh() }
    }

    @ViewBuilder
    private var unmapped: some View {
        if let types = model.unmappedWithData {
            Section("With data, not read by VitalStream") {
                if types.isEmpty {
                    Text("None found.")
                }
                ForEach(types, id: \.self) { type in
                    Text(TypeDiagnosticsRow.shortName(type))
                }
            }
        }
    }
}
