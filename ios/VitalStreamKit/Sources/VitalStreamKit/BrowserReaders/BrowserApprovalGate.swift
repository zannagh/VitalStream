import CryptoKit
import Foundation

/// What must hold before the phone signs a browser grant (docs/web-reading.md): the request fetched from the server by
/// the QR's id, still pending, with the QR's public key and the SHA-256 of the QR's secret; and the owner authenticated
/// for this approval, right before signing. Nothing is signed, wrapped or sent otherwise.
public struct BrowserApprovalGate: Sendable {
    private let fetch: @Sendable (UUID) async throws -> BrowserRequestView?
    private let owner: any OwnerAuthenticating

    public init(fetch: @escaping @Sendable (UUID) async throws -> BrowserRequestView?, owner: any OwnerAuthenticating) {
        self.fetch = fetch
        self.owner = owner
    }

    /// The server's request for `offer`, checked; the screen shows it, and only a request that matches is approvable.
    public func check(_ offer: BrowserReaderOffer) async throws -> BrowserRequestView {
        guard let request = try await fetch(offer.requestId) else {
            throw BrowserRequestMismatch.notFound
        }
        try Self.verify(request, against: offer)
        return request
    }

    /// Checks the request again, asks the owner, and only then runs `sign`, which signs, wraps and sends.
    public func approve(_ offer: BrowserReaderOffer, sign: @Sendable () async throws -> Void) async throws {
        _ = try await check(offer)
        try await authenticate()
        try await sign()
    }

    func authenticate() async throws {
        guard await owner.authenticate(reason: "Approve this browser to read the data you ticked") else {
            throw BrowserApprovalNotAuthenticated()
        }
    }

    static func verify(_ request: BrowserRequestView, against offer: BrowserReaderOffer) throws {
        try verify(request, requestId: offer.requestId, publicKey: offer.publicKey, secret: offer.secret)
    }

    static func verify(_ request: BrowserRequestView, requestId: UUID, publicKey: Data, secret: Data) throws {
        guard request.requestId == requestId else {
            throw BrowserRequestMismatch.otherRequest
        }
        guard request.state == "pending" else {
            throw BrowserRequestMismatch.notPending
        }
        guard request.publicKey == publicKey else {
            throw BrowserRequestMismatch.otherKey
        }
        guard ConstantTime.equals(request.secretHash, Data(SHA256.hash(data: secret))) else {
            throw BrowserRequestMismatch.otherSecret
        }
    }
}
