import Foundation

/// What the next manifest of an account must follow from.
enum PhoneManifestBase: Equatable {
    /// A new account: the first manifest is the genesis.
    case newAccount
    /// Server-made keys: the next manifest is the handover.
    case serverKeys(signed: Data, pin: ManifestPin)
    /// The last manifest the server confirmed.
    case confirmed(PhoneManifestPin)

    /// The time of the last manifest in this format, if there is one.
    var lastTimeMs: Int64? {
        guard case .confirmed(let pin) = self else {
            return nil
        }
        return pin.signedAtMs
    }
}
