import CryptoKit
import Foundation

@testable import VitalStreamKit

/// A fresh folder under the temporary directory, removed by `remove`, with a software sealing key: never the Keychain or
/// the Secure Enclave.
struct SlotFolder {
    let url = FileManager.default.temporaryDirectory
        .appendingPathComponent("VitalStreamSlotTests", isDirectory: true)
        .appendingPathComponent(UUID().uuidString, isDirectory: true)
    let key = P256.KeyAgreement.PrivateKey()

    func store(key other: P256.KeyAgreement.PrivateKey? = nil) throws -> FilePhoneManifestSlots {
        try FilePhoneManifestSlots(folder: url, sealer: .software(other ?? key))
    }

    /// A new account's slot, which the app cannot start yet (nothing builds `NoServerManifest`): made with another base,
    /// then changed through `update`.
    static func startNewAccount(_ store: FilePhoneManifestSlots, _ user: UUID) throws {
        let old = ManifestPin(userId: user, identityKey: Data(count: 32), keyEpoch: 1, counter: 1, manifestHash: Data(count: 32))
        try store.create(user, base: .serverKeys(signed: Data([0]), pin: old))
        try store.update(user) { $0.base = .newAccount }
    }

    func remove() {
        try? FileManager.default.removeItem(at: url)
    }
}
