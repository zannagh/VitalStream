import Foundation

/// A recovery ready to send: the opened manifest, the change 4 with its new keys and new recovery code, and the old
/// identity key's signature over it, made in `prepare` so the old key is not kept. The old code stays in memory only until
/// the proof is made.
public struct PhoneRecoveryPrepared: Sendable {
    let opened: RecoveryOpened
    let plan: PhoneMovePlan
    let keyChange: KeyChangeSigner
    let code: RecoveryCode

    /// The new recovery code, shown once, to write down: the old one stops working when the recovery is carried out.
    public var recoveryCode: String {
        plan.keys.recoveryCode.formatted()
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
