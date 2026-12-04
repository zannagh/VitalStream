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

    func remove() {
        try? FileManager.default.removeItem(at: url)
    }
}
