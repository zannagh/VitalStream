/// What the first-pairing screen shows before the phone trusts a server: the host in large type, the full URL and the
/// identity key's fingerprint as words. First pairing is trust on first use, so the person is asked.
public struct PairingProposal: Equatable, Sendable {
    public let offer: PairingOffer
    public let identityWords: [String]

    public init(offer: PairingOffer) throws {
        self.offer = offer
        identityWords = try FingerprintWords.words(for: offer.identityKeyFingerprint)
    }

    public var host: String { offer.server.host }
    public var fullURL: String { offer.server.url.absoluteString }
}
