import Foundation

/// What the sync remembers between runs. Nothing in it is a credential or says which data a person has: anchors, the
/// salt of the source ids and when a sync last completed. It belongs to one pairing and goes when that is wiped.
public struct SyncState: Equatable, Sendable, Codable {
    public let deviceId: UUID
    public var anchors: [String: Data]
    public let sourceSalt: Data
    public var lastCompleted: Date?

    public init(deviceId: UUID) {
        self.deviceId = deviceId
        anchors = [:]
        var generator = SystemRandomNumberGenerator()
        sourceSalt = Data((0..<32).map { _ in UInt8.random(in: .min ... .max, using: &generator) })
    }
}
