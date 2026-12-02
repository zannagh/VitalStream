import Foundation
import Observation

/// The diagnostics screen's data: per type the app reads, what Health holds and how far the sync got, and which other
/// types hold data the sync does not read. Everything stays on the phone.
@MainActor
@Observable
public final class SyncDiagnosticsModel {
    public private(set) var rows: [TypeDiagnostics] = []
    /// Types the map does not list that hold data; nil until checked.
    public private(set) var unmappedWithData: [String]?
    /// Types the map does not list that could not be checked: the app never asked to read them, and does not.
    public private(set) var unmappedNotChecked: [String] = []
    public private(set) var isWorking = false
    /// Series Health has not yet given whole; the sync reads each again later.
    public private(set) var waitingSeries = 0

    @ObservationIgnored private let types: [String]
    @ObservationIgnored private let inventory: any HealthInventory
    @ObservationIgnored private let state: @MainActor () -> SyncState?
    @ObservationIgnored private let progress: @MainActor () -> [String: TypeProgress]

    public init(
        types: [String],
        inventory: any HealthInventory,
        state: @escaping @MainActor () -> SyncState?,
        progress: @escaping @MainActor () -> [String: TypeProgress]
    ) {
        self.types = types.sorted()
        self.inventory = inventory
        self.state = state
        self.progress = progress
    }

    /// The sync's view of every type, then what Health says about each: request status and date range.
    public func load() async {
        refresh()
        await working {
            for index in rows.indices {
                let type = rows[index].type
                rows[index].request = await inventory.requestStatus(of: type)
                rows[index].range = try? await inventory.dateRange(of: type)
            }
        }
    }

    /// Re-reads the sync's side only, keeping what Health said.
    public func refresh() {
        let saved = state()
        waitingSeries = saved?.deferredSeries.count ?? 0
        let seen = progress()
        let old = Dictionary(uniqueKeysWithValues: rows.map { ($0.type, $0) })
        rows = types.map { type in
            var row = TypeDiagnostics.make(type: type, state: saved, progress: seen[type])
            row.request = old[type]?.request ?? .unknown
            row.healthCount = old[type]?.healthCount
            row.range = old[type]?.range
            return row
        }
    }

    /// Counts the samples Health holds of each type; slow for large histories.
    public func countAll() async {
        await working {
            for index in rows.indices {
                rows[index].healthCount = try? await inventory.count(of: rows[index].type)
            }
        }
    }

    /// Lists the types the map does not list that hold data, among those the app may already read. It asks for no
    /// access: the others are listed as not checked.
    public func checkUnmapped(_ candidates: [String] = HealthTypeCandidates.unmapped) async {
        await working {
            var found: [String] = []
            var notChecked: [String] = []
            for type in candidates {
                guard await inventory.requestStatus(of: type) == .asked else {
                    notChecked.append(type)
                    continue
                }
                if (try? await inventory.dateRange(of: type)) != nil {
                    found.append(type)
                }
            }
            unmappedWithData = found
            unmappedNotChecked = notChecked
        }
    }

    private func working(_ body: () async -> Void) async {
        guard !isWorking else {
            return
        }
        isWorking = true
        defer {
            isWorking = false
        }
        await body()
    }
}
