/// The pairing screen to show. Each step of pairing has exactly one.
public enum PairingState: Equatable, Sendable {
    case loading
    /// The stored pairing cannot be read now (before the first unlock, say). Nothing was deleted.
    case unavailable
    case enterServer
    /// "Is this your server?", with the fingerprints the phone will pin.
    case confirmPairing(PairingProposal)
    case enrolling(PairingProposal)
    /// "Is this your server?" for a setup QR, with the queue-signing key's fingerprint the phone will pin.
    case confirmSetup(PhoneSetupProposal)
    case enrollingSetup(PhoneSetupProposal)
    /// "Is this your server?" for a recovery QR, before this app becomes the account's recovery device.
    case confirmRecovery(PhoneSetupProposal)
    case enrollingRecovery(PhoneSetupProposal)
    /// Enrolled with a setup QR: the phone makes the account's keys, shows the recovery kit and sends the first manifest.
    case settingUp(PairingRecord)
    case paired(PairingRecord)
    /// This app is the account's recovery device, for recovering a lost phone's keys with the recovery kit.
    case recovering(PairingRecord)
}
