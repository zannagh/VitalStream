import Foundation
import VitalStreamKit

/// Whether the owner turned syncing on for the current pairing. A new pairing has to be turned on again. Holds a device
/// id only, nothing secret.
@MainActor
struct SyncConsent {
    private nonisolated static let key = "sync.enabledForDevice"
    let credentials: any CredentialStore

    var isGiven: Bool {
        guard let device = pairedDevice else {
            return false
        }
        return UserDefaults.standard.string(forKey: Self.key) == device
    }

    func give() {
        UserDefaults.standard.set(pairedDevice, forKey: Self.key)
    }

    nonisolated static func forget() {
        UserDefaults.standard.removeObject(forKey: key)
    }

    private var pairedDevice: String? {
        guard let data = try? credentials.read(.pairing),
              let record = try? JSONDecoder().decode(PairingRecord.self, from: data)
        else {
            return nil
        }
        return record.deviceId.uuidString
    }
}
