import Foundation

/// The server's answer to a new kit: a receipt when it was taken, `dueAt` when it waits 24 hours.
struct PhoneKitRenewalAnswer: Decodable, Sendable {
    let dueAt: String?

    var due: Date? {
        guard let dueAt else {
            return nil
        }
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.date(from: dueAt) ?? ISO8601DateFormatter().date(from: dueAt)
    }
}
