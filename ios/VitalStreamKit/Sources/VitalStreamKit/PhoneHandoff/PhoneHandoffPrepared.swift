import CryptoKit
import Foundation

/// A move between phones ready to send, on the new phone: the opened manifest's pin and recovery id, the handoff, the change 3
/// with new keys and a new kit, the old identity key's signature over it, the old upload key the old phone handed over (for
/// the co-signature) and the verifier of the owner's current code (for the proof): the code itself is not kept once it
/// opened the keys.
public struct PhoneHandoffPrepared: Sendable {
    let oldPin: PhoneManifestPin
    let recoveryId: UUID
    let handoffId: UUID
    let plan: PhoneMovePlan
    let keyChange: KeyChangeSigner
    let oldUpload: Curve25519.Signing.PrivateKey
    let verifier: Data

    /// The new recovery code, shown once, to write down: the old one stops working when the move is taken.
    public var recoveryCode: String {
        plan.keys.recoveryCode.formatted()
    }

    /// The new identity key's eight words, for the new kit.
    public var identityWords: [String] {
        (try? FingerprintWords.words(for: Fingerprint.of(plan.manifest.identityKey, role: .phoneIdentity))) ?? []
    }

    /// The key epoch and counter of the new manifest, for the new kit.
    public var kitKeyEpoch: Int64 {
        plan.manifest.keyEpoch
    }

    public var kitCounter: Int64 {
        plan.manifest.counter
    }

    /// The groups of the new code (1 to 8) the owner types back.
    public var groupsToTypeBack: [Int] {
        plan.recoveryChallenge.map { $0 + 1 }
    }

    /// Whether the owner typed back the asked groups (numbered 1 to 8), and the new recovery seal opens.
    public func confirms(_ typed: [Int: String]) -> Bool {
        plan.confirmsRecovery(Dictionary(uniqueKeysWithValues: typed.map { ($0.key - 1, $0.value) }))
    }
}
