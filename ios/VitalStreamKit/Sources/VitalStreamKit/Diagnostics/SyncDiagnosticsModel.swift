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
    /// Each of the three has its own: opening the screen reads for a long time, and must not swallow a tap.
    public private(set) var isLoading = false
    public private(set) var isCounting = false
    public private(set) var isChecking = false
    /// How many types the running or last count is done with.
    public private(set) var countedTypes = 0
    /// Series Health has not yet given whole; the sync reads each again later.
    public private(set) var waitingSeries = 0

    /// Types counted at the same time, so that one slow type does not hold up all others.
    private static let parallelCounts = 3

    @ObservationIgnored private let types: [String]
    @ObservationIgnored private let countLimit: Duration
    @ObservationIgnored private let inventory: any HealthInventory
    @ObservationIgnored private let state: @MainActor () -> SyncState?
    @ObservationIgnored private let progress: @MainActor () -> [String: TypeProgress]

    public init(
        types: [String],
        inventory: any HealthInventory,
        state: @escaping @MainActor () -> SyncState?,
        progress: @escaping @MainActor () -> [String: TypeProgress],
        countLimit: Duration? = nil
    ) {
        self.countLimit = countLimit ?? HealthLimits.count
        self.types = types.sorted()
        self.inventory = inventory
        self.state = state
        self.progress = progress
    }

    /// Whether this model's rows are those of `types`.
    public func reads(_ types: [String]) -> Bool {
        self.types == types.sorted()
    }

    /// The sync's view of every type, then what Health says about each: request status and date range.
    public func load() async {
        refresh()
        // A screen that was left cancels its load; the one opened right after waits for that one to end.
        while isLoading, !Task.isCancelled {
            try? await Task.sleep(for: .milliseconds(100))
        }
        await working(\.isLoading) {
            var timeouts = 0
            for type in types where !Task.isCancelled {
                let request = await inventory.requestStatus(of: type)
                update(type) { $0.request = request }
                // Health is not answering: more dates would each wait as long.
                guard timeouts < HealthLimits.timeoutsPerSync else {
                    continue
                }
                do {
                    let range = try await inventory.dateRange(of: type)
                    update(type) { $0.range = range }
                } catch SyncStop.healthTimedOut {
                    timeouts += 1
                } catch {
                    update(type) { $0.range = nil }
                }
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
            row.isCounting = old[type]?.isCounting ?? false
            row.countError = old[type]?.countError
            return row
        }
    }

    /// Counts the samples Health holds of each type; slow for large histories. Every type ends with a number or with
    /// the reason why there is none, as soon as it is known.
    public func countAll() async {
        await working(\.isCounting) {
            countedTypes = 0
            for type in types {
                update(type) { ($0.healthCount, $0.countError) = (nil, nil) }
            }
            await withTaskGroup(of: Void.self) { group in
                var rest = types.makeIterator()
                for _ in 0..<Self.parallelCounts {
                    if let type = rest.next() {
                        group.addTask { await self.count(type) }
                    }
                }
                for await _ in group {
                    if let type = rest.next() {
                        group.addTask { await self.count(type) }
                    }
                }
            }
        }
    }

    private func count(_ type: String) async {
        update(type) { $0.isCounting = true }
        defer {
            update(type) { $0.isCounting = false }
            countedTypes += 1
        }
        guard await inventory.requestStatus(of: type) != .notAsked else {
            update(type) { $0.countError = HealthReadError.notAsked }
            return
        }
        do {
            let total = try await Deadline.run(
                within: countLimit, error: SyncStop.healthTimedOut
            ) { [inventory] in
                try await inventory.count(of: type) { seen in
                    Task { @MainActor in self.saw(seen, of: type) }
                }
            }
            update(type) { $0.healthCount = total }
        } catch {
            update(type) { $0.countError = HealthReadError.text(error) }
        }
    }

    /// One that comes after the count ended is ignored.
    private func saw(_ count: Int, of type: String) {
        update(type) { row in
            if row.isCounting {
                row.healthCount = max(row.healthCount ?? 0, count)
            }
        }
    }

    private func update(_ type: String, _ body: (inout TypeDiagnostics) -> Void) {
        if let index = rows.firstIndex(where: { $0.type == type }) {
            body(&rows[index])
        }
    }

    /// Lists the types the map does not list that hold data, among those the app may already read. It asks for no
    /// access: the others are listed as not checked.
    public func checkUnmapped(_ candidates: [String] = HealthTypeCandidates.unmapped) async {
        await working(\.isChecking) {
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

    private func working(
        _ flag: ReferenceWritableKeyPath<SyncDiagnosticsModel, Bool>, _ body: () async -> Void
    ) async {
        guard !self[keyPath: flag] else {
            return
        }
        self[keyPath: flag] = true
        defer {
            self[keyPath: flag] = false
        }
        await body()
    }
}
