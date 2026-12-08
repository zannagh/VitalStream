import Foundation

/// Health's changes plus, while the owner has context data turned on, the events recorded on this iPhone. Context types
/// are only read in the recent window: they are small, new, and never history, so a re-scan does not resend them. The
/// anchor of a context type is the sequence number of the last event the server acknowledged.
public struct ContextChangeSource: HealthChangeSource {
    public static let pageSize = 500

    private let base: any HealthChangeSource
    private let log: any ContextEventLog
    /// The owner turned it on here, and the account's signed manifest lists the groups (see `SyncEngine`).
    private let isEnabled: @Sendable () -> Bool
    /// Where a workout's start and end come from; they are recorded into the log when their type is synced.
    private let marks: (any WorkoutMarkReading)?

    public init(
        base: any HealthChangeSource, log: any ContextEventLog, isEnabled: @escaping @Sendable () -> Bool,
        marks: (any WorkoutMarkReading)? = nil
    ) {
        self.base = base
        self.log = log
        self.isEnabled = isEnabled
        self.marks = marks
    }

    public var types: [String] {
        base.types + (isEnabled() ? ContextEvent.types : [])
    }

    public func changes(of type: String, in window: SampleWindow, after anchor: Data?, limit: Int) async throws -> HealthChanges {
        guard ContextEvent.isContextType(type) else {
            return try await base.changes(of: type, in: window, after: anchor, limit: limit)
        }
        guard isEnabled(), case .startingFrom = window else {
            return HealthChanges(added: [], deleted: [], anchor: nil)
        }
        if type == ContextEvent.workoutType, let marks {
            // A failed read (Health locked, slow) leaves the marks for the next sync; it never holds up this one.
            let found = (try? await marks.newMarks()) ?? []
            if !found.isEmpty, isEnabled() {
                log.record(contentsOf: found)
            }
        }
        // The anchor is what the server acknowledged: those events are done with.
        let acknowledged = Self.sequence(of: anchor)
        if acknowledged > 0 {
            log.drop(type: type, upTo: acknowledged)
        }
        let events = log.events(of: type, after: acknowledged, limit: min(limit, Self.pageSize))
        guard let last = events.last else {
            return HealthChanges(added: [], deleted: [], anchor: nil)
        }
        return HealthChanges(
            added: events.filter { $0.deletes == nil }.map(\.sample), deleted: events.compactMap(\.deletes),
            anchor: Self.anchor(last.sequence))
    }

    public func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        try await base.retrySeries(of: type, uuid: uuid)
    }

    public func mayUpload(type: String) -> Bool {
        !ContextEvent.isContextType(type) || isEnabled()
    }

    static func anchor(_ sequence: Int64) -> Data {
        withUnsafeBytes(of: sequence.bigEndian) { Data($0) }
    }

    static func sequence(of anchor: Data?) -> Int64 {
        guard let anchor, anchor.count == 8 else {
            return 0
        }
        return anchor.reduce(Int64(0)) { ($0 << 8) | Int64($1) }
    }
}
