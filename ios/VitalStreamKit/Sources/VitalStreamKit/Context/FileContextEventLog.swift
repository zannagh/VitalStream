import Foundation

/// The event log: a JSON snapshot, and a journal of the events recorded since, appended one line each (see
/// `ContextJournal`). The log is held in memory after the first read. Every `compactEvery` events, when it holds more
/// than `capacity`, and on every drop, it is pruned and written whole (atomically) and the journal starts again. A wipe
/// deletes both files. A file that exists but cannot be read now (before the first unlock) is never taken for an empty
/// one: nothing is cached, recorded or written over until it can be read; an event recorded meanwhile is lost. A file
/// that reads but does not decode counts as empty. The highest number given out is also kept in a file of its own
/// (written with every event: the journal holds numbers that may have been sent, and they must never come again).
public final class FileContextEventLog: ContextEventLog, @unchecked Sendable {
    /// Nothing older is sent. Shorter than the shortest life of a tombstone on the server: 30 days, of which deleting
    /// context data uses up the 7-day undo window at once, which leaves 23.
    public static let retention: TimeInterval = 21 * 24 * 3600
    /// About 55 hours of Detailed tracking. When full, track points go first and visits last.
    public static let capacity = 20_000
    /// Journal lines before the log is written whole again.
    static let compactEvery = 256

    private let url: URL
    private let now: @Sendable () -> Date
    private let capacity: Int
    private let journal: ContextJournal
    private let lock = NSLock()
    private var cache: Stored?
    private var journalLines = 0

    public convenience init(url: URL, now: @escaping @Sendable () -> Date = { Date() }) {
        self.init(url: url, now: now, capacity: Self.capacity)
    }

    init(url: URL, now: @escaping @Sendable () -> Date, capacity: Int) {
        self.url = url
        self.now = now
        self.capacity = capacity
        journal = ContextJournal(url: url.deletingPathExtension().appendingPathExtension("journal"))
    }

    public static func standard() -> FileContextEventLog {
        let directory = (try? FileManager.default.url(
            for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)) ?? FileManager.default.temporaryDirectory
        return FileContextEventLog(url: directory.appendingPathComponent("context-events.json"))
    }

    public func record(_ event: ContextEvent) {
        lock.withLock {
            // An event iOS handed over again is not recorded twice (`RecentEventKeys`).
            guard var stored = load(), stored.recent.admit(event) else {
                return
            }
            var next = event
            stored.last += 1
            next.sequence = stored.last
            stored.events.append(next)
            writeHighWater(stored.last)
            journal.append(next)
            journalLines += 1
            cache = stored
            if journalLines >= Self.compactEvery || stored.events.count > capacity {
                save(stored)
            }
        }
    }

    /// A few events go to the journal as `record` puts them; more (a workout route's points) are written with the log
    /// in one go, instead of a journal line and a counter write for each.
    public func record(contentsOf events: [ContextEvent]) {
        guard events.count >= Self.compactEvery else {
            events.forEach(record)
            return
        }
        lock.withLock {
            guard var stored = load() else {
                return
            }
            for event in events where stored.recent.admit(event) {
                var next = event
                stored.last += 1
                next.sequence = stored.last
                stored.events.append(next)
            }
            writeHighWater(stored.last)
            save(stored)
        }
    }

    public func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent] {
        // Nothing older than the retention is sent, whatever is still in the file: the server forgets a tombstone, and an older event sent again would come back as new.
        let oldest = now().addingTimeInterval(-Self.retention)
        return lock.withLock {
            Array((load()?.events ?? []).filter { $0.type == type && $0.sequence > anchor && $0.time >= oldest }.prefix(limit))
        }
    }

    /// The journal goes in any case; what it held stays in memory until the next full write.
    public func drop(type: String, upTo sequence: Int64) {
        lock.withLock {
            guard var stored = load() else {
                return
            }
            let before = stored.events.count
            stored.events.removeAll { $0.type == type && $0.sequence <= sequence }
            if stored.events.count != before {
                save(stored)
                journal.clear()
                journalLines = 0
            }
        }
    }

    /// Deletes the log and its journal, also when they cannot be read. Keeps the counter: a number is never given
    /// twice, so an anchor saved earlier can never hide a new event.
    public func wipe() {
        lock.withLock {
            let last = load()?.last
            journal.clear()
            journalLines = 0
            try? FileManager.default.removeItem(at: url)
            cache = last.map { Stored(last: $0) }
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
        var recent = RecentEventKeys()

        init(last: Int64 = 0) {
            self.last = last
        }

        // A file from before the recent keys has none.
        init(from decoder: any Decoder) throws {
            let values = try decoder.container(keyedBy: CodingKeys.self)
            last = try values.decode(Int64.self, forKey: .last)
            events = try values.decode([ContextEvent].self, forKey: .events)
            recent = try values.decodeIfPresent(RecentEventKeys.self, forKey: .recent) ?? RecentEventKeys()
        }
    }

    // The snapshot and the journal after it, read once; events the snapshot already holds are not taken twice. Nil, and
    // nothing cached, while a file cannot be read.
    private func load() -> Stored? {
        if let cache {
            return cache
        }
        guard let data = ProtectedFile.contents(of: url), let lines = journal.read(), let mark = readHighWater() else {
            return nil
        }
        var stored = (try? JSONDecoder().decode(Stored.self, from: data)) ?? Stored()
        let journaled = lines.filter { $0.sequence > stored.last }
        stored.events += journaled
        for event in journaled {
            _ = stored.recent.admit(event)
        }
        journalLines = journaled.count
        // An unreadable or lost file does not send the numbers back to zero: the highest one lives in a file of its own.
        stored.last = max(stored.last, journaled.last?.sequence ?? 0, mark)
        cache = stored
        return stored
    }

    private var highWaterURL: URL {
        url.deletingPathExtension().appendingPathExtension("seq")
    }

    // 0 when there is none; nil when it cannot be read now.
    private func readHighWater() -> Int64? {
        ProtectedFile.contents(of: highWaterURL).map { Int64(String(decoding: $0, as: UTF8.self)) ?? 0 }
    }

    // Never lowers it, and never writes when it cannot be read.
    private func writeHighWater(_ last: Int64) {
        guard let current = readHighWater(), last > current else {
            return
        }
        try? Data(String(last).utf8).write(to: highWaterURL, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
    }

    // Prunes, writes the whole log, and starts the journal again only once that is written. A full log is pruned to
    // leave room for a journal's worth, so it is not written whole again for every new point.
    private func save(_ stored: Stored) {
        var pruned = stored
        let oldest = now().addingTimeInterval(-Self.retention)
        let room = capacity > Self.compactEvery * 2 ? capacity - Self.compactEvery : capacity
        pruned.events = Self.pruned(stored.events.filter { $0.time >= oldest }, to: stored.events.count > capacity ? room : capacity)
        cache = pruned
        writeHighWater(pruned.last)
        guard let data = try? JSONEncoder().encode(pruned) else {
            return
        }
        guard (try? data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])) != nil else {
            return
        }
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var excluded = url
        try? excluded.setResourceValues(values)
        journal.clear()
        journalLines = 0
    }
}
