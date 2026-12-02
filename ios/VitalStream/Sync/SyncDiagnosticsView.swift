import SwiftUI
import VitalStreamKit

/// Per type the app reads: what Health holds next to how far the sync got, and which other types hold data. Everything
/// here is read on this iPhone and never uploaded.
struct SyncDiagnosticsView: View {
    @State private var model = AppServices.shared.diagnostics()

    var body: some View {
        List {
            Section {
                Button("Count samples in Health", systemImage: "number") {
                    Task { await model.countAll() }
                }
                Button("Check other Health types for data", systemImage: "magnifyingglass") {
                    Task { await model.checkUnmapped() }
                }
                if model.isWorking {
                    ProgressView()
                        .frame(maxWidth: .infinity)
                        .accessibilityLabel("Working")
                }
            } footer: {
                Text("Read on this iPhone only; nothing on this screen is uploaded. Uploaded counts are since the app started.")
            }
            if model.waitingSeries > 0 {
                Section {
                    Label("\(model.waitingSeries) heartbeat series or routes wait", systemImage: "clock")
                    Text("Health gave fewer points of them than it holds. Nothing of them is sent until it gives all; VitalStream asks again later and the rest of the sync goes on.")
                        .font(.footnote)
                }
            }
            unmapped
            Section {
                ForEach(model.rows) { row in
                    TypeDiagnosticsRow(row: row)
                }
            } header: {
                Label("Types VitalStream reads", systemImage: "list.bullet")
            }
        }
        .privacyCover()
        .navigationTitle("Sync diagnostics")
        .task { await model.load() }
        .refreshable { model.refresh() }
    }

    @ViewBuilder
    private var unmapped: some View {
        if let types = model.unmappedWithData {
            Section("With data, not read by VitalStream") {
                if types.isEmpty {
                    Label("None found.", systemImage: "checkmark.circle")
                        .foregroundStyle(.secondary)
                }
                ForEach(types, id: \.self) { type in
                    Text(TypeDiagnosticsRow.shortName(type))
                }
                if !model.unmappedNotChecked.isEmpty {
                    Text("\(model.unmappedNotChecked.count) more not checked: VitalStream has no read access to them.")
                        .font(.footnote)
                }
            }
        }
    }
}
