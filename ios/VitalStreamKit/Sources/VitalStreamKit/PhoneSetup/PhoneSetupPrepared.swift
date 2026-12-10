import Foundation

/// A new account's keys, made on this phone after the server said it holds no manifest: what the phone shows the owner
/// (the recovery kit and the two groups to type back) and what it signs and sends once they did.
public struct PhoneSetupPrepared: Sendable {
    /// The server's signed "no manifest", the only way to start a new account's slot.
    let proof: NoServerManifest
    let plan: PhoneMovePlan

    /// The recovery code, shown once, to write down.
    public var recoveryCode: String {
        plan.keys.recoveryCode.formatted()
    }

    /// The key epoch and counter of the first manifest (both 1), for the recovery kit.
    public var kitKeyEpoch: Int64 {
        plan.manifest.keyEpoch
    }

    public var kitCounter: Int64 {
        plan.manifest.counter
    }

    /// The identity key's eight words, for the recovery kit.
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
