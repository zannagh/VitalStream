import Foundation

/// What a client without a pin got from the phone's screen, its QR code or the recovery kit, never from the server. The
/// two minimums stop a server from starting the client on an older state.
public struct PhoneManifestFirstUse: Sendable {
    public let userId: UUID
    public let identityFingerprint: Data
    public let minKeyEpoch: Int64
    public let minCounter: Int64

    public init(userId: UUID, identityFingerprint: Data, minKeyEpoch: Int64, minCounter: Int64) {
        self.userId = userId
        self.identityFingerprint = identityFingerprint
        self.minKeyEpoch = minKeyEpoch
        self.minCounter = minCounter
    }
}
