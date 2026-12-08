import Foundation

/// A recovery ready to send: the opened manifest and its pin (not its keys: the old identity key has signed its part of the
/// change 4 in `prepare`, and the old group keys are sealed as history under the new root key), the change 4 with its new
/// keys and new recovery code, and the old identity key's signature. The old code stays in memory only until the proof is
/// made.
public struct PhoneRecoveryPrepared: Sendable {
    let oldSigned: Data
    let oldPin: PhoneManifestPin
    let recoveryId: UUID
    let plan: PhoneMovePlan
    let keyChange: KeyChangeSigner
    let code: RecoveryCode

    /// The new recovery code, shown once, to write down: the old one stops working when the recovery is carried out.
    public var recoveryCode: String {
        plan.keys.recoveryCode.formatted()
    }

    /// The key epoch and counter of the new manifest, for the recovery kit: a recovery refuses any manifest older than
    /// these, so the server cannot serve one from before the kit.
    public var kitKeyEpoch: Int64 {
        plan.manifest.keyEpoch
    }

    public var kitCounter: Int64 {
        plan.manifest.counter
    }

    /// The new identity key's eight words, for the new recovery kit.
    public var identityWords: [String] {
        (try? FingerprintWords.words(for: Fingerprint.of(plan.manifest.identityKey, role: .phoneIdentity))) ?? []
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
