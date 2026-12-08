import Foundation

/// One of the account's passkeys as the phone lists it: when it was added and the start of its credential id.
public struct PhonePasskey: Decodable, Identifiable, Equatable, Sendable {
    public let id: UUID
    public let createdAt: String
    public let hint: String

    /// When it was added, as the server says.
    public var added: Date? {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.date(from: createdAt) ?? ISO8601DateFormatter().date(from: createdAt)
    }
}
