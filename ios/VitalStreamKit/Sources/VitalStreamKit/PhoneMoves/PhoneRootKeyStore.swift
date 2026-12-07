import CryptoKit
import Foundation
import LocalAuthentication

/// RK on this phone (docs/phone-keys.md): sealed to a P-256 key in the Secure Enclave whose use needs Face ID, Touch ID or
/// the passcode, kept only as its wrapped form in the slot folder (left out of backups), so only this phone, unlocked by its
/// owner, opens RK. Sealing needs no prompt; opening asks the owner. Beside it, the move's key seals (already under RK) and
/// the phone's own sealing and upload keys, sealed under a key derived from RK.
struct PhoneRootKeyStore: Sendable {
    static let keyFileName = "rk.key"

    let folder: URL
    private let sealer: PhoneSlotSealer

    init(folder: URL, sealer: PhoneSlotSealer) {
        self.folder = folder
        self.sealer = sealer
    }

    /// The store on this phone. The Secure Enclave key is made once, with its use bound to the owner's authentication.
    static func secureEnclave(folder: URL) throws -> PhoneRootKeyStore {
        try FilePhoneManifestSlots.prepare(folder)
        let wrapped = try PhoneSlotKeyFile.loadOrCreate(folder.appendingPathComponent(keyFileName)) {
            var error: Unmanaged<CFError>?
            guard let access = SecAccessControlCreateWithFlags(
                nil, kSecAttrAccessibleWhenPasscodeSetThisDeviceOnly, [.privateKeyUsage, .userPresence], &error)
            else {
                throw PhoneManifestSigningError.slotKeyUnavailable
            }
            return try SecureEnclave.P256.KeyAgreement.PrivateKey(accessControl: access).dataRepresentation
        }
        guard let key = try? SecureEnclave.P256.KeyAgreement.PrivateKey(dataRepresentation: wrapped) else {
            throw PhoneManifestSigningError.slotKeyUnavailable
        }
        return PhoneRootKeyStore(folder: folder, sealer: PhoneSlotSealer(publicKey: key.publicKey) { _ in
            throw PhoneManifestSigningError.slotKeyUnavailable
        })
    }

    /// A sealer that opens with the Secure Enclave key, after `context` evaluated the owner's authentication.
    static func opener(folder: URL, context: LAContext) throws -> PhoneSlotSealer {
        guard let wrapped = try SlotFiles.read(folder.appendingPathComponent(keyFileName)),
              let key = try? SecureEnclave.P256.KeyAgreement.PrivateKey(
                  dataRepresentation: wrapped, authenticationContext: context)
        else {
            throw PhoneManifestSigningError.slotKeyUnavailable
        }
        return PhoneSlotSealer(publicKey: key.publicKey) { try key.sharedSecretFromKeyAgreement(with: $0) }
    }

    /// Stores RK, the move's seals and the phone's own keys for the account; written whole, the old file replaced.
    func store(_ plan: PhoneMovePlan) throws {
        // The plain copies made here are wiped when done; CryptoKit's own keys wipe themselves.
        var rootKey = plan.keys.rootKey.withUnsafeBytes { Data($0) }
        var own = plan.keys.sealing.rawRepresentation + plan.keys.upload.rawRepresentation
        defer {
            rootKey.resetBytes(in: 0..<rootKey.count)
            own.resetBytes(in: 0..<own.count)
        }
        let file = PhoneKeyFile(
            keyEpoch: plan.manifest.keyEpoch,
            sealedRootKey: try sealer.seal(rootKey, context: try Self.context(plan.userId, plan.manifest.keyEpoch)),
            seals: plan.seals,
            ownKeys: try ChaChaPoly.seal(own, using: Self.ownKey(plan.keys.rootKey, plan.userId)).combined)
        try SlotFiles.locked(folder, name(plan.userId)) {
            try SlotFiles.write(try JSONEncoder().encode(file), folder, name(plan.userId), exclusive: false)
        }
    }

    /// RK of the account's stored key epoch, opened with `opener` (which asked the owner).
    func rootKey(userId: UUID, opener: PhoneSlotSealer) throws -> SymmetricKey {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(name(userId))) else {
            throw PhoneManifestSigningError.noSlot
        }
        let file = try JSONDecoder().decode(PhoneKeyFile.self, from: data)
        var plain = try opener.open(file.sealedRootKey, context: try Self.context(userId, file.keyEpoch))
        defer {
            plain.resetBytes(in: 0..<plain.count)
        }
        return SymmetricKey(data: plain)
    }

    private func name(_ userId: UUID) -> String {
        "\(userId.uuidString.lowercased()).keys"
    }

    private static func context(_ userId: UUID, _ keyEpoch: Int64) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.addASCII("VS1")
            try writer.addASCII("phone-rk")
            try writer.add(userId)
            try writer.add(keyEpoch)
        }
    }

    static func ownKey(_ rootKey: SymmetricKey, _ userId: UUID) -> SymmetricKey {
        HKDF<SHA256>.deriveKey(
            inputKeyMaterial: rootKey, info: Data("VS1 phone-own-keys".utf8) + withUnsafeBytes(of: userId.uuid) { Data($0) },
            outputByteCount: 32)
    }
}
