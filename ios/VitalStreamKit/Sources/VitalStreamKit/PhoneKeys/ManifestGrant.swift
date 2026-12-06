import Foundation

/// A grant in force: its id and the SHA-256 of the signed grant (a `BrowserGrant`).
public struct ManifestGrant: Equatable, Sendable {
    public let grantId: UUID
    public let hash: Data

    public init(grantId: UUID, hash: Data) {
        self.grantId = grantId
        self.hash = hash
    }
}
