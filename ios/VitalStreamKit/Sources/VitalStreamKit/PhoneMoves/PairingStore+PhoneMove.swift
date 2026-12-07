import Foundation

public extension PairingStore {
    /// The move to phone keys for `record`, through this pairing's device session and stored manifest pin.
    func phoneMoveFlow(record: PairingRecord) -> PhoneMoveFlow {
        PhoneMoveFlow(device: deviceSession, gate: ManifestGate(store: credentials, device: deviceSession), record: record)
    }
}
