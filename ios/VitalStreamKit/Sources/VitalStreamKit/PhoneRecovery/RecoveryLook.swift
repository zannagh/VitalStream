/// What the recovery screen shows after `PairingStore.lookAtRecovery`.
public enum RecoveryLook: Equatable, Sendable {
    /// The server knows this iPhone as the recovery device and nothing was sent: the owner enters the kit, or gives up.
    /// Only a server's answer leads here, as giving up deletes the pairing.
    case enterKit
    /// The recovery was sent and waits its 24 hours.
    case waiting
    /// A change of keys was signed here, but no clear answer to it ever came: it may wait at the server, or never have arrived.
    /// No read of the server tells which.
    case sentWithoutAnswer
    /// The server did not say where it stands. Nothing changed; try again, or leave.
    case obstacle(RecoveryObstacle)
    /// The key store cannot be used, the server answered for another account, or this iPhone holds the keys but its pairing could not be finished: why, and try
    /// again. This iPhone may be the account's only phone, so nothing here deletes anything.
    case tryAgain(String)
    /// The pairing moved on (`PairingStore.state`): an ordinary phone now, or no longer the recovery device.
    case left
}
