/// Why a scanned or received pairing offer is refused.
public enum PairingOfferError: Error, Equatable, Sendable {
    case notAPairingCode
    /// The server in it is not an HTTPS origin the app accepts.
    case unusableServer
    case expired
}
