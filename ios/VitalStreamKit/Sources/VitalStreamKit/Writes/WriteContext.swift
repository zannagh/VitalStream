import Foundation

/// What the phone itself knows when it checks items: never taken from an item. The user id and the queue-signing key
/// come from the manifest the sync verified against the pins made at pairing; the device id from the pairing record.
public struct WriteContext: Equatable, Sendable {
    public let userId: UUID
    public let deviceId: UUID
    public let queueSigningKey: Data

    public init(userId: UUID, deviceId: UUID, queueSigningKey: Data) {
        self.userId = userId
        self.deviceId = deviceId
        self.queueSigningKey = queueSigningKey
    }
}
