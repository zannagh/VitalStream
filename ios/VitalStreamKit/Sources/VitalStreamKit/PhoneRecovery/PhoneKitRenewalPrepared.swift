import Foundation

/// A new kit ready to send: the change 4 with new keys and a new recovery code, and the old identity key's signature over
/// it, made in `prepare` so the old keys are not kept.
public struct PhoneKitRenewalPrepared: Sendable {
    let plan: PhoneMovePlan
    let keyChange: KeyChangeSigner

    /// The new recovery code, shown once, to write down: the old kit stops working once the server takes the change.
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
