import Foundation

/// The server's current manifest as signed, checked, with its pin and the server's time: what a move to phone keys starts
/// from. `moveAllowed` says whether the server lets this account move (unsigned; the server checks it at every step).
public struct ServerKeysNow: Sendable {
    public let signed: Data
    public let pin: ManifestPin
    public let serverTime: Date
    public let moveAllowed: Bool
}
