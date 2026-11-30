import Foundation

/// When each type last sent something. Which types a person has data for is health information, so this is kept in
/// memory only, for the status view, and never written to disk.
final class LastSeenLog: @unchecked Sendable {
    private let lock = NSLock()
    private var device: UUID?
    private var dates: [String: Date] = [:]

    func record(_ types: [String], at date: Date, for deviceId: UUID) {
        lock.lock()
        defer {
            lock.unlock()
        }
        if device != deviceId {
            device = deviceId
            dates = [:]
        }
        for type in types {
            dates[type] = date
        }
    }

    /// Empty for any other pairing than the one recorded.
    func values(for deviceId: UUID) -> [String: Date] {
        lock.lock()
        defer {
            lock.unlock()
        }
        return device == deviceId ? dates : [:]
    }
}
