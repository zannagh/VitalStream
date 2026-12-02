import Foundation

/// The event log in one JSON file. Writes are atomic; an unreadable file counts as empty.
public final class FileContextEventLog: ContextEventLog, @unchecked Sendable {
    public static let retention: TimeInterval = 28 * 24 * 3600
    public static let capacity = 5_000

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
            stored.last += 1
            next.sequence = stored.last
            stored.events.append(next)
            let oldest = now().addingTimeInterval(-Self.retention)
            stored.events = Array(stored.events.filter { $0.time >= oldest }.suffix(Self.capacity))
            save(stored)
        }
    }

    public func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent] {
        lock.withLock { Array(load().events.filter { $0.type == type && $0.sequence > anchor }.prefix(limit)) }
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

    private struct Stored: Codable {
        var last: Int64 = 0
        var events: [ContextEvent] = []
    }

    private func load() -> Stored {
        guard let data = try? Data(contentsOf: url) else {
            return Stored()
        }
        return (try? JSONDecoder().decode(Stored.self, from: data)) ?? Stored()
    }

    private func save(_ stored: Stored) {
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
