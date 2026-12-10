import SwiftUI
import VitalStreamKit

/// Per type the app reads: what Health holds next to how far the sync got, and which other types hold data. Everything
/// here is read on this iPhone and never uploaded.
struct SyncDiagnosticsView: View {
    @State private var model = AppServices.shared.diagnostics()

    private let breadcrumb = AppServices.shared.breadcrumb
    private let unsupported = HealthTypeCatalog.unsupported()

    var body: some View {
        List {
            UploadStatusSection()
            if case .paired(let record) = AppServices.shared.pairing.state {
                PhoneMoveSection(record: record)
                CredentialApprovalSection(record: record)
                PasskeysSection(record: record)
                HistoryResyncSection()
                HistoryRetirementSection(record: record)
            }
            lastRun
            WakeLogSection(log: AppServices.shared.wakes.log)
            Section {
                Button("Count samples in Health", systemImage: "number") {
                    Task { await model.countAll() }
                }
                .disabled(model.isCounting)
                if model.isCounting {
                    ProgressView(value: Double(model.countedTypes), total: Double(max(model.rows.count, 1))) {
                        Text("Counted \(model.countedTypes) of \(model.rows.count) types")
                    }
                }
                Button("Check other Health types for data", systemImage: "magnifyingglass") {
                    Task { await model.checkUnmapped() }
                }
                .disabled(model.isChecking)
                if model.isLoading || model.isChecking {
                    ProgressView(model.isChecking ? "Checking other types" : "Reading access and dates")
                        .frame(maxWidth: .infinity)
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
            notOnThisSystem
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
        .task {
            breadcrumb.begin(.diagnostics)
            defer { breadcrumb.end(.diagnostics) }
            await model.load()
        }
        .refreshable { model.refresh() }
    }

    @ViewBuilder
    private var lastRun: some View {
        if !breadcrumb.unfinished.isEmpty {
            Section {
                ForEach(breadcrumb.unfinished, id: \.self) { phase in
                    Label(phase.rawValue, systemImage: "exclamationmark.triangle")
                }
            } header: {
                Text("Unfinished when the app last ended")
            } footer: {
                Text("The app crashed or iOS ended it during this step.")
            }
        }
    }

    @ViewBuilder
    private var notOnThisSystem: some View {
        if !unsupported.isEmpty {
            Section("Not known to this iOS version, skipped") {
                ForEach(unsupported, id: \.self) { type in
                    Text(TypeDiagnosticsRow.shortName(type))
                }
            }
        }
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
