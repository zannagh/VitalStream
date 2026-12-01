import Foundation

/// Per type, what the sync did since the app started, for the diagnostics screen. Memory only.
final class TypeProgressLog: @unchecked Sendable {
    private let lock = NSLock()
    private var device: UUID?
    private var values: [String: TypeProgress] = [:]

    /// Pages the server acknowledged; an empty page means that window is caught up.
    func acknowledged(_ pages: [String: HealthChanges], recent: Bool, for deviceId: UUID) {
        update(deviceId) { values in
            for (type, page) in pages {
                var progress = values[type] ?? TypeProgress()
                progress.acknowledged += page.added.count
                if recent {
                    progress.recentCaughtUp = page.isEmpty
                } else {
                    progress.historyCaughtUp = page.isEmpty
                }
                progress.lastError = nil
                values[type] = progress
            }
        }
    }

    /// The types whose read or upload failed. The text never carries server text or health values.
    func failed(_ types: [String], error: any Error, for deviceId: UUID) {
        let text = (error as? SyncStop)?.explanation ?? "Stopped (\(String(describing: type(of: error))))."
        update(deviceId) { values in
            for type in types {
                values[type, default: TypeProgress()].lastError = text
            }
        }
    }

    /// Empty for any other pairing than the one recorded.
    func values(for deviceId: UUID) -> [String: TypeProgress] {
        lock.lock()
        defer {
            lock.unlock()
        }
        return device == deviceId ? values : [:]
    }

    private func update(_ deviceId: UUID, _ body: (inout [String: TypeProgress]) -> Void) {
        lock.lock()
        defer {
            lock.unlock()
        }
        if device != deviceId {
            device = deviceId
            values = [:]
        }
        body(&values)
    }
}
