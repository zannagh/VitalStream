/// What the first-pairing screen shows before the phone trusts a server: the host in large type, the full URL and the
/// identity key's fingerprint as words. First pairing is trust on first use, so the person is asked. When the person
/// chose another server before scanning, the screen says so: the code's server is the one the phone pairs with.
public struct PairingProposal: Equatable, Sendable {
    public let offer: PairingOffer
    public let identityWords: [String]
    /// The server the person chose before scanning, if any.
    public let chosenServer: ServerAddress?

    public init(offer: PairingOffer, chosenServer: ServerAddress? = nil) throws {
        self.offer = offer
        self.chosenServer = chosenServer
        identityWords = try FingerprintWords.words(for: offer.identityKeyFingerprint)
    }

    public var host: String { offer.server.host }
    public var fullURL: String { offer.server.url.absoluteString }

    /// The code's server and the chosen one, when they differ.
    public var mismatch: (code: String, chosen: String)? {
        offer.server.mismatch(chosen: chosenServer)
    }
}
