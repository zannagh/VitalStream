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
    /// The key file `sealer` was made from: nothing is stored under a key that was deleted since. Nil for a key in memory.
    private let wrappedKey: Data?

    init(folder: URL, sealer: PhoneSlotSealer, wrappedKey: Data? = nil) {
        self.folder = folder
        self.sealer = sealer
        self.wrappedKey = wrappedKey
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
        let sealer = PhoneSlotSealer(publicKey: key.publicKey) { _ in throw PhoneManifestSigningError.slotKeyUnavailable }
        return PhoneRootKeyStore(folder: folder, sealer: sealer, wrappedKey: wrapped)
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

    /// Stores RK, the move's seals and the phone's own keys for the account; written whole. A file with other keys is
    /// archived first: they may be the account's only ones. The same keys, stored again for a retry, just replace it.
    func store(_ plan: PhoneMovePlan) throws {
        if plan.manifest.change == .genesis {
            // A new account counts its epochs from 1 again: an earlier handover says nothing about these keys.
            try PhoneKeyRetirement.removeMarker(plan.userId, folder: folder)
        }
        try write(plan, name(plan.userId)) { current in
            let stored = try? JSONDecoder().decode(PhoneKeyFile.self, from: current)
            if stored?.keyEpoch != plan.manifest.keyEpoch || stored?.seals != plan.seals {
                try SlotFiles.keepArchived(folder, name(plan.userId))
            }
        }
    }

    /// Stores a new kit's keys beside the current ones, until the server took the change (`promotePending`) or did not
    /// (`discardPending`). The current keys stay in use meanwhile, so a restart leaves a working phone either way.
    func storePending(_ plan: PhoneMovePlan) throws {
        try write(plan, Self.pendingName(plan.userId))
    }

    /// Makes the pending keys the account's keys. False when none are pending.
    @discardableResult
    func promotePending(userId: UUID) throws -> Bool {
        try SlotFiles.locked(folder, name(userId)) {
            guard let pending = try SlotFiles.read(folder.appendingPathComponent(Self.pendingName(userId))) else {
                return false
            }
            try SlotFiles.write(pending, folder, name(userId), exclusive: false)
            unlink(folder.appendingPathComponent(Self.pendingName(userId)).path)
            return true
        }
    }

    /// Deletes this phone's keys of the account up to `keyEpoch` (RK's file, its seals, the pending and archived ones) once
    /// the server unpaired it after a handoff was started, and the Secure Enclave key that wraps RK, unless another file still needs it: newer keys,
    /// another account's, also archived ones or those of a recovery that was set aside. (Archived slots do not: they are
    /// sealed to the slot key.) A damaged file is left; one that fails does not keep the others, and its error is thrown.
    static func forget(userId: UUID, upTo keyEpoch: Int64, in folder: URL) throws {
        let active = fileName(userId)
        try lockedWithKey(userId, folder) {
            let names = [active, pendingName(userId)] + (try SlotFiles.archivedNames(folder, active))
            try SlotFiles.forEach(names) { name in
                guard let data = try SlotFiles.read(folder.appendingPathComponent(name)),
                      let epoch = PhoneKeyFile.keyEpoch(of: data), epoch <= keyEpoch
                else {
                    return
                }
                try SlotFiles.remove(folder, name)
            }
            if try !SlotFiles.names(folder).contains(where: needsKey) {
                try SlotFiles.remove(folder, keyFileName)
            }
        }
    }

    /// Forgets the pending keys: the server never took the change they belong to.
    func discardPending(userId: UUID) throws {
        try SlotFiles.locked(folder, name(userId)) {
            unlink(folder.appendingPathComponent(Self.pendingName(userId)).path)
        }
    }

    // The shared key's lock, then the account's: no account's keys are stored while the key they need is being deleted.
    private static func lockedWithKey<Result>(_ userId: UUID, _ folder: URL, _ body: () throws -> Result) throws -> Result {
        try SlotFiles.locked(folder, keyFileName) {
            try SlotFiles.locked(folder, fileName(userId), body)
        }
    }

    // Whether the file `name` holds an RK sealed to the shared key: `.keys`, `.pending-keys`, an archived `.keys`, `.parked`.
    private static func needsKey(_ name: String) -> Bool {
        [".keys", ".pending-keys", ".parked"].contains { name.hasSuffix($0) }
            || name.contains(".keys.") && name.hasSuffix(SlotFiles.archivedSuffix)
    }

    private func write(_ plan: PhoneMovePlan, _ fileName: String, replacing: (Data) throws -> Void = { _ in }) throws {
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
        try Self.lockedWithKey(plan.userId, folder) {
            if let wrappedKey, try SlotFiles.read(folder.appendingPathComponent(Self.keyFileName)) != wrappedKey {
                throw PhoneManifestSigningError.slotKeyUnavailable
            }
            if let current = try SlotFiles.read(folder.appendingPathComponent(fileName)) {
                try replacing(current)
            }
            try SlotFiles.write(try JSONEncoder().encode(file), folder, fileName, exclusive: false)
        }
    }

    /// RK of the account's stored key epoch, opened with `opener` (which asked the owner).
    func rootKey(userId: UUID, opener: PhoneSlotSealer) throws -> SymmetricKey {
        try rootKey(of: try file(userId), userId: userId, opener: opener)
    }

    /// The identity key and the keys of the `wanted` groups `pin` lists, opened under RK with `opener` (which asked the
    /// owner); no other group key is opened. The pin's key epoch must be the stored one, and every key must belong to the
    /// public key the pin lists.
    func heldKeys(pin: PhoneManifestPin, opener: PhoneSlotSealer, groups wanted: Set<String>) throws -> PhoneHeldKeys {
        let file = try file(pin.userId)
        guard file.keyEpoch == pin.keyEpoch else {
            throw VS1Error.unacceptableKey
        }
        let rootKey = try rootKey(of: file, userId: pin.userId, opener: opener)
        let identity = try Curve25519.Signing.PrivateKey(
            rawRepresentation: try open(file, KeySealContext.identityTarget, 0, pin.identityKey, pin.userId, rootKey))
        var groups: [String: Curve25519.KeyAgreement.PrivateKey] = [:]
        for listed in pin.listed where wanted.contains(listed.group) {
            let raw = try open(file, listed.group, listed.groupEpoch, listed.publicKey, pin.userId, rootKey)
            groups["\(listed.group)/\(listed.groupEpoch)"] = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: raw)
        }
        return PhoneHeldKeys(pin: pin, identity: identity, groups: groups)
    }

    /// Every key of the stored epoch (the identity key, the group keys `pin` lists and the history keys), opened under RK
    /// with `opener` (which asked the owner), for a new kit that seals them all under a new RK. Each key must belong to the
    /// public key its seal names, and every key `pin` lists must be there.
    func allKeys(pin: PhoneManifestPin, opener: PhoneSlotSealer) throws -> KeyHandoffKeys {
        let file = try file(pin.userId)
        guard file.keyEpoch == pin.keyEpoch else {
            throw VS1Error.unacceptableKey
        }
        let rootKey = try rootKey(of: file, userId: pin.userId, opener: opener)
        let identity = try Curve25519.Signing.PrivateKey(
            rawRepresentation: try open(file, KeySealContext.identityTarget, 0, pin.identityKey, pin.userId, rootKey))
        var groups: [HandoffGroupKey] = []
        for seal in file.seals where seal.target != KeySealContext.identityTarget {
            let raw = try open(file, seal.target, seal.groupEpoch, seal.publicKey, pin.userId, rootKey)
            groups.append(HandoffGroupKey(
                group: seal.target, groupEpoch: seal.groupEpoch, privateKey: try .init(rawRepresentation: raw)))
        }
        let complete = pin.listed.allSatisfy { listed in
            groups.contains { $0.group == listed.group && $0.groupEpoch == listed.groupEpoch }
        }
        guard complete else {
            throw VS1Error.unacceptableKey
        }
        return KeyHandoffKeys(identity: identity, groups: groups)
    }

    /// The phone's own upload key of the stored epoch, opened under RK with `opener` (which asked the owner); it must be
    /// the one `pin` names. It signs what only the pinned phone may ask for, such as removing a passkey.
    func uploadKey(pin: PhoneManifestPin, opener: PhoneSlotSealer) throws -> Curve25519.Signing.PrivateKey {
        let file = try file(pin.userId)
        guard file.keyEpoch == pin.keyEpoch else {
            throw VS1Error.unacceptableKey
        }
        let rootKey = try rootKey(of: file, userId: pin.userId, opener: opener)
        var own = try ChaChaPoly.open(ChaChaPoly.SealedBox(combined: file.ownKeys), using: Self.ownKey(rootKey, pin.userId))
        defer {
            own.resetBytes(in: 0..<own.count)
        }
        guard own.count == 64 else {
            throw VS1Error.unacceptableKey
        }
        let upload = try Curve25519.Signing.PrivateKey(rawRepresentation: own.subdata(in: 32..<64))
        guard upload.publicKey.rawRepresentation == pin.phone.uploadKey else {
            throw VS1Error.unacceptableKey
        }
        return upload
    }

    func file(_ userId: UUID) throws -> PhoneKeyFile {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(name(userId))) else {
            throw PhoneManifestSigningError.noSlot
        }
        return try JSONDecoder().decode(PhoneKeyFile.self, from: data)
    }

    // The seal of `target` at `groupEpoch` with `publicKey`; KeySealContext makes the content prove that public key.
    private func open(
        _ file: PhoneKeyFile, _ target: String, _ groupEpoch: Int64, _ publicKey: Data, _ userId: UUID, _ rootKey: SymmetricKey
    ) throws -> Data {
        guard let seal = file.seals.first(where: {
            $0.target == target && $0.groupEpoch == groupEpoch && $0.publicKey == publicKey
        }) else {
            throw VS1Error.unacceptableKey
        }
        let context = try KeySealContext.key(
            userId: userId, keyEpoch: file.keyEpoch, target: target, groupEpoch: groupEpoch, publicKey: publicKey)
        return try PhoneKeySeal.open(seal.sealed, under: rootKey, context: context)
    }

    func rootKey(of file: PhoneKeyFile, userId: UUID, opener: PhoneSlotSealer) throws -> SymmetricKey {
        var plain = try opener.open(file.sealedRootKey, context: try Self.context(userId, file.keyEpoch))
        defer {
            plain.resetBytes(in: 0..<plain.count)
        }
        return SymmetricKey(data: plain)
    }

    private static func pendingName(_ userId: UUID) -> String {
        "\(userId.uuidString.lowercased()).pending-keys"
    }

    func name(_ userId: UUID) -> String {
        Self.fileName(userId)
    }

    static func fileName(_ userId: UUID) -> String {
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
