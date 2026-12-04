import Foundation

/// A phone that holds the keys: its X25519 key for content sealed to it and its Ed25519 upload-signing key.
public struct ManifestPhone: Equatable, Sendable {
    public let phoneId: UUID
    public let sealingKey: Data
    public let uploadKey: Data

    public init(phoneId: UUID, sealingKey: Data, uploadKey: Data) {
        self.phoneId = phoneId
        self.sealingKey = sealingKey
        self.uploadKey = uploadKey
    }
}
