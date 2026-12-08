/// Where pairing stands; one screen each.
public enum PairingState: Equatable, Sendable {
    case loading
    /// The stored pairing cannot be read right now. Nothing is deleted.
    case unavailable
    case enterServer
    /// A typed URL, shown back for confirmation before anything is sent to it.
    case confirmServer(ServerAddress)
    case signIn(ServerAddress)
    case passphrase(ServerAddress)
    case confirmPairing(PairingProposal)
    case enrolling(PairingProposal)
    case paired(PairingRecord)
    /// This app is the account's recovery device: the owner recovers the keys of a lost phone with the recovery kit.
    case recovering(PairingRecord)
}
