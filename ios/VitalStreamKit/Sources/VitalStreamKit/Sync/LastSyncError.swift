import Foundation

/// Why the last sync that failed did, and when: one of the app's own sentences, never server text or health values.
/// Kept over app starts until a sync completes or the iPhone is unpaired.
public struct LastSyncError: Equatable, Sendable, Codable {
    public let text: String
    public let date: Date

    private static let key = "sync.lastError"

    static func load(_ defaults: UserDefaults?) -> LastSyncError? {
        defaults?.data(forKey: key).flatMap { try? JSONDecoder().decode(LastSyncError.self, from: $0) }
    }

    func save(_ defaults: UserDefaults?) {
        defaults?.set(try? JSONEncoder().encode(self), forKey: Self.key)
    }

    public static func forget(_ defaults: UserDefaults?) {
        defaults?.removeObject(forKey: key)
    }
}
