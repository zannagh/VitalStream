import Foundation

/// Both steps run whole inside the session, so no answer that arrives stores a rotated secret in between.
extension DeviceSession {
    func credentialsToPark() throws -> ParkedCredentials {
        guard let pairing = try store.read(.pairing), let key = try store.read(.deviceKey),
              let secret = try store.read(.deviceSecret)
        else {
            throw DeviceSessionError.notPaired
        }
        return ParkedCredentials(
            pairing: pairing, deviceKey: key, deviceSecret: secret, pendingSecret: try store.read(.pendingSecret),
            pendingAcknowledged: try store.read(.pendingAcknowledged))
    }

    /// Deletes the credentials, the pairing first, if they still are `parked`. False, with nothing deleted, when they are not.
    func wipe(ifStill parked: ParkedCredentials) throws -> Bool {
        guard try credentialsToPark() == parked else {
            return false
        }
        try store.wipe()
        return true
    }
}
