import CryptoKit
import Foundation

/// A move the phone prepared and the test read passed: what it shows the owner (the recovery kit and the two groups to type
/// back) and what it signs and sends once they did.
public struct PhoneMovePrepared: Sendable {
    let moveId: UUID
    let oldSigned: Data
    let oldPin: ManifestPin
    /// The old identity key's signature over the change, made in `prepare`: the old key itself is not kept.
    let keyChange: KeyChangeSigner
    let plan: PhoneMovePlan
    /// The server's time when it gave its manifest, for the signing time.
    let serverTime: Date?

    /// The recovery code, shown once, to write down.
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

    /// The new identity key's eight words, for the recovery kit.
    public var identityWords: [String] {
        (try? FingerprintWords.words(for: Fingerprint.of(plan.manifest.identityKey, role: .phoneIdentity))) ?? []
    }

    /// The groups of the code (1 to 8) the owner types back.
    public var groupsToTypeBack: [Int] {
        plan.recoveryChallenge.map { $0 + 1 }
    }

    /// Whether the owner typed back the asked groups (numbered 1 to 8), and the recovery seal opens.
    public func confirms(_ typed: [Int: String]) -> Bool {
        plan.confirmsRecovery(Dictionary(uniqueKeysWithValues: typed.map { ($0.key - 1, $0.value) }))
    }
}
