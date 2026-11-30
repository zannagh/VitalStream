import Foundation

/// What the sync remembers between runs. Nothing in it is a credential: anchors, when each type last arrived, and the
/// salt of the source ids. It belongs to one pairing.
public struct SyncState: Equatable, Sendable, Codable {
    public let deviceId: UUID
    public var anchors: [String: Data]
    public var lastSeen: [String: Date]
    public let sourceSalt: Data
    public var lastCompleted: Date?

    public init(deviceId: UUID) {
        self.deviceId = deviceId
        anchors = [:]
        lastSeen = [:]
        var generator = SystemRandomNumberGenerator()
        sourceSalt = Data((0..<32).map { _ in UInt8.random(in: .min ... .max, using: &generator) })
    }
}
