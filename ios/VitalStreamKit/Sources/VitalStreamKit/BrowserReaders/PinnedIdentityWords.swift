import Foundation

/// The identity key's words from the confirmed manifest pin in the phone's slot.
enum PinnedIdentityWords {
    static func words(userId: UUID, slots: any PhoneManifestSlots) throws -> [String]? {
        let identityKey = try slots.update(userId) { slot -> Data? in
            guard case .confirmed(let pin) = slot.base else { return nil }
            return pin.identityKey
        }
        return try identityKey.map { try FingerprintWords.words(for: Fingerprint.of($0, role: .phoneIdentity)) }
    }
}
