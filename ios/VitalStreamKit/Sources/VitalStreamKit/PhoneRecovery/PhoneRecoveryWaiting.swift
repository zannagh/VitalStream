import Foundation

/// The server's answer to a recovery request: when the 24 hours are over, unless the old phone or the owner cancels it.
struct PhoneRecoveryWaiting: Decodable, Sendable {
    let dueAt: String

    var due: Date? {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.date(from: dueAt) ?? ISO8601DateFormatter().date(from: dueAt)
    }
}
