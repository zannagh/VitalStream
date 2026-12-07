import Foundation

/// A browser's request as the server holds it, fetched by the QR's id before anything is shown as approvable
/// (docs/web-reading.md): its state, public key and secret hash, when it was made and until when it waits, and which
/// browser sent it, in the server's fixed words.
public struct BrowserRequestView: Equatable, Sendable, Decodable {
    public let requestId: UUID
    public let state: String
    public let publicKey: Data
    public let secretHash: Data
    public let createdAtMs: Int64
    public let expiresAtMs: Int64
    public let browser: String

    public init(requestId: UUID, state: String, publicKey: Data, secretHash: Data, createdAtMs: Int64, expiresAtMs: Int64, browser: String) {
        self.requestId = requestId
        self.state = state
        self.publicKey = publicKey
        self.secretHash = secretHash
        self.createdAtMs = createdAtMs
        self.expiresAtMs = expiresAtMs
        self.browser = browser
    }

    public var createdAt: Date {
        Date(timeIntervalSince1970: Double(createdAtMs) / 1000)
    }
}
