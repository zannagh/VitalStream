/// What the setup screen shows before the phone trusts a server (trust on first use, as at pairing): the host in large
/// type, the full URL and the queue-signing key's fingerprint as words. When the person chose another server before
/// scanning, the screen says so: the QR's server is the one the phone pairs with.
public struct PhoneSetupProposal: Equatable, Sendable {
    public let offer: PhoneSetupOffer
    public let queueSigningWords: [String]
    /// The server the person chose before scanning, if any.
    public let chosenServer: ServerAddress?

    public init(offer: PhoneSetupOffer, chosenServer: ServerAddress? = nil) throws {
        self.offer = offer
        self.chosenServer = chosenServer
        queueSigningWords = try FingerprintWords.words(for: offer.queueSigningKeyFingerprint)
    }

    public var host: String { offer.server.host }
    public var fullURL: String { offer.server.url.absoluteString }

    /// The QR's server and the chosen one, when they differ, for "This code is for X, not Y": the hosts, or the whole
    /// origins when only the port differs.
    public var mismatch: (code: String, chosen: String)? {
        guard let chosenServer, chosenServer != offer.server else {
            return nil
        }
        return chosenServer.host == offer.server.host
            ? (offer.server.origin, chosenServer.origin)
            : (offer.server.host, chosenServer.host)
    }
}
