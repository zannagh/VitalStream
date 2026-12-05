import Foundation

/// The event log in one JSON file. Writes are atomic; an unreadable file counts as empty.
public final class FileContextEventLog: ContextEventLog, @unchecked Sendable {
    /// Nothing older is sent. Shorter than the shortest life of a tombstone on the server: 30 days, of which deleting
    /// context data uses up the 7-day undo window at once, which leaves 23.
    public static let retention: TimeInterval = 21 * 24 * 3600
    /// About 55 hours of Detailed tracking. When full, track points go first and visits last.
    public static let capacity = 20_000

    private let url: URL
    private let now: @Sendable () -> Date
    private let lock = NSLock()

    public init(url: URL, now: @escaping @Sendable () -> Date = { Date() }) {
        self.url = url
        self.now = now
    }

    public static func standard() -> FileContextEventLog {
        let directory = (try? FileManager.default.url(
            for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)) ?? FileManager.default.temporaryDirectory
        return FileContextEventLog(url: directory.appendingPathComponent("context-events.json"))
    }

    public func record(_ event: ContextEvent) {
        lock.withLock {
            var stored = load()
            var next = event
            stored.last = max(stored.last, highWater()) + 1
            next.sequence = stored.last
            stored.events.append(next)
            let oldest = now().addingTimeInterval(-Self.retention)
            stored.events = Self.pruned(stored.events.filter { $0.time >= oldest }, to: Self.capacity)
            save(stored)
        }
    }

    public func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent] {
        // Nothing older than the retention is sent, whatever is still in the file: the server forgets a tombstone, and an older event sent again would come back as new.
        let oldest = now().addingTimeInterval(-Self.retention)
        return lock.withLock {
            Array(load().events.filter { $0.type == type && $0.sequence > anchor && $0.time >= oldest }.prefix(limit))
        }
    }

    public func drop(type: String, upTo sequence: Int64) {
        lock.withLock {
            var stored = load()
            let before = stored.events.count
            stored.events.removeAll { $0.type == type && $0.sequence <= sequence }
            if stored.events.count != before {
                save(stored)
            }
        }
    }

    /// Keeps the counter: a number is never given twice, so an anchor saved earlier can never hide a new event.
    public func wipe() {
        lock.withLock {
            var stored = load()
            stored.events = []
            save(stored)
        }
    }

    /// At most `capacity` events: the oldest track points are dropped first, then the oldest other events, and visits
    /// only when nothing else is left. The order is kept.
    static func pruned(_ events: [ContextEvent], to capacity: Int) -> [ContextEvent] {
        var excess = events.count - capacity
        guard excess > 0 else {
            return events
        }
        var dropped = Set<Int>()
        for rank in 0..<3 {
            for (index, event) in events.enumerated() where excess > 0 && pruneRank(of: event) == rank {
                dropped.insert(index)
                excess -= 1
            }
        }
        return events.enumerated().filter { !dropped.contains($0.offset) }.map(\.element)
    }

    private static func pruneRank(of event: ContextEvent) -> Int {
        switch event.type {
        case ContextEvent.trackType: 0
        case ContextEvent.visitType: 2
        default: 1
        }
    }

    private struct Stored: Codable {
        var last: Int64 = 0
        var events: [ContextEvent] = []
    }

    private func load() -> Stored {
        var stored = Stored()
        if let data = try? Data(contentsOf: url), let decoded = try? JSONDecoder().decode(Stored.self, from: data) {
            stored = decoded
        }
        // An unreadable or lost file does not send the numbers back to zero: the highest one lives in a file of its own.
        stored.last = max(stored.last, highWater())
        return stored
    }

    private var highWaterURL: URL {
        url.deletingPathExtension().appendingPathExtension("seq")
    }

    private func highWater() -> Int64 {
        (try? String(contentsOf: highWaterURL, encoding: .utf8)).flatMap { Int64($0) } ?? 0
    }

    private func save(_ stored: Stored) {
        try? Data(String(stored.last).utf8).write(to: highWaterURL, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        guard let data = try? JSONEncoder().encode(stored) else {
            return
        }
        try? data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var excluded = url
        try? excluded.setResourceValues(values)
    }
}
