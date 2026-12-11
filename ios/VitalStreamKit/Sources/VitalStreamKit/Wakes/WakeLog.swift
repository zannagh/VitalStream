import Foundation
import Observation

/// The last background wakes, newest first, kept over app starts in the app's defaults (readable once the iPhone was
/// unlocked after starting, as background wakes need). Times, triggers, counts and the app's own labels only: no
/// health values. Also the types iOS refused background delivery for at the last launch.
@MainActor
@Observable
public final class WakeLog {
    static let capacity = 50
    private static let entriesKey = "sync.wakeLog"
    private static let refusedKey = "sync.backgroundDeliveryRefused"

    public private(set) var entries: [WakeLogEntry]
    /// Types HealthKit would not wake the app for, by identifier; empty when every one was accepted.
    public private(set) var refusedDelivery: [String]

    @ObservationIgnored private let defaults: UserDefaults?
    @ObservationIgnored private let now: @Sendable () -> Date

    public init(defaults: UserDefaults?, now: @escaping @Sendable () -> Date = { Date() }) {
        self.defaults = defaults
        self.now = now
        entries = defaults?.data(forKey: Self.entriesKey)
            .flatMap { try? JSONDecoder().decode([WakeLogEntry].self, from: $0) } ?? []
        refusedDelivery = defaults?.stringArray(forKey: Self.refusedKey) ?? []
    }

    /// A log in memory only that starts with `entries`: the demo's.
    convenience init(entries: [WakeLogEntry]) {
        self.init(defaults: nil)
        self.entries = entries
    }

    /// A new wake; returns its id.
    func begin(_ trigger: WakeTrigger) -> UUID {
        let entry = WakeLogEntry(date: now(), trigger: trigger)
        entries.insert(entry, at: 0)
        entries = Array(entries.prefix(Self.capacity))
        save()
        return entry.id
    }

    /// Another wake answered by the one with `id`.
    func joined(_ id: UUID) {
        update(id) { $0.wakes += 1 }
    }

    /// The wake found the iPhone locked and waited until it was unlocked.
    func unlocked(_ id: UUID) {
        update(id) { $0.afterUnlock = true }
    }

    /// The first outcome stays: a wake whose time ran out stays cut short when its pass ends later.
    func finish(_ id: UUID, _ outcome: WakeOutcome) {
        update(id) { entry in
            if entry.outcome == nil {
                entry.outcome = outcome
            }
        }
    }

    public func noteDelivery(refused types: [String]) {
        refusedDelivery = types.sorted()
        defaults?.set(refusedDelivery, forKey: Self.refusedKey)
    }

    private func update(_ id: UUID, _ change: (inout WakeLogEntry) -> Void) {
        guard let index = entries.firstIndex(where: { $0.id == id }) else {
            return
        }
        change(&entries[index])
        save()
    }

    private func save() {
        defaults?.set(try? JSONEncoder().encode(entries), forKey: Self.entriesKey)
    }
}
