import Foundation

/// The event log in one JSON file. Writes are atomic; an unreadable file counts as empty.
public final class FileContextEventLog: ContextEventLog, @unchecked Sendable {
    public static let retention: TimeInterval = 30 * 24 * 3600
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
            var all = load()
            var next = event
            next.sequence = (all.last?.sequence ?? 0) + 1
            all.append(next)
            let oldest = now().addingTimeInterval(-Self.retention)
            all = Array(all.filter { $0.time >= oldest }.suffix(Self.capacity))
            save(all)
        }
    }

    public func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent] {
        lock.withLock { Array(load().filter { $0.type == type && $0.sequence > anchor }.prefix(limit)) }
    }

    public func wipe() {
        lock.withLock { try? FileManager.default.removeItem(at: url) }
    }

    private func load() -> [ContextEvent] {
        guard let data = try? Data(contentsOf: url) else {
            return []
        }
        return (try? JSONDecoder().decode([ContextEvent].self, from: data)) ?? []
    }

    private func save(_ events: [ContextEvent]) {
        guard let data = try? JSONEncoder().encode(events) else {
            return
        }
        try? data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var excluded = url
        try? excluded.setResourceValues(values)
    }
}
