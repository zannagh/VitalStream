/// The pairing screen to show. Each step of pairing has exactly one.
public enum PairingState: Equatable, Sendable {
    case loading
    /// The stored pairing cannot be read now (before the first unlock, say). Nothing was deleted.
    case unavailable
    case enterServer
    /// A typed address, shown back to the person before anything is sent to it.
    case confirmServer(ServerAddress)
    case signIn(ServerAddress)
    case passphrase(ServerAddress)
    /// "Is this your server?", with the fingerprints the phone will pin.
    case confirmPairing(PairingProposal)
    case enrolling(PairingProposal)
    case paired(PairingRecord)
    /// This app is the account's recovery device, for recovering a lost phone's keys with the recovery kit.
    case recovering(PairingRecord)
}
