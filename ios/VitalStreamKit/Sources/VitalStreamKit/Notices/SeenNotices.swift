import Foundation

/// The notices this iPhone showed already, by id. Ids only: no text, no secrets. The demo uses a copy in memory.
public final class SeenNotices: @unchecked Sendable {
    private static let key = "notices.seen"
    private let defaults: UserDefaults?
    private var memory: Set<String> = []
    private let lock = NSLock()

    /// Kept in `defaults` (the app's settings).
    public init(defaults: UserDefaults) {
        self.defaults = defaults
    }

    /// Kept in memory only.
    public init() {
        defaults = nil
    }

    public var ids: Set<String> {
        lock.withLock { defaults.map { Set($0.stringArray(forKey: Self.key) ?? []) } ?? memory }
    }

    /// Remembers `ids`, keeping at most the newest 200 given in one call plus what was there.
    public func insert(_ new: [UUID]) {
        lock.withLock {
            var all = defaults.map { $0.stringArray(forKey: Self.key) ?? [] } ?? Array(memory)
            for id in new.map(\.uuidString) where !all.contains(id) {
                all.append(id)
            }
            all = Array(all.suffix(500))
            if let defaults {
                defaults.set(all, forKey: Self.key)
            } else {
                memory = Set(all)
            }
        }
    }

    public func forget() {
        lock.withLock {
            defaults?.removeObject(forKey: Self.key)
            memory = []
        }
    }
}
