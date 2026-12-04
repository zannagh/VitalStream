import Foundation

/// What a manifest says apart from its place in the chain and its time.
struct ManifestContent: Equatable {
    static let nothing = ManifestContent(identity: Data(), keyEpoch: 0, phone: nil, groups: [], grants: [])

    let identity: Data
    let keyEpoch: Int64
    let phone: ManifestPhone?
    let groups: [ManifestGroupKey]
    let grants: [ManifestGrant]

    /// What `manifest` changed from this content.
    func step(to manifest: PhoneManifest) -> CorrectionStep {
        let next = ManifestContent(of: manifest)
        let changed = groups.filter { !next.groups.contains($0) } + next.groups.filter { !groups.contains($0) }
        return CorrectionStep(
            counter: manifest.counter, signedAtMs: manifest.signedAtMs, change: manifest.change,
            identityChanged: identity != next.identity, phoneChanged: phone != next.phone,
            groupsChanged: Set(changed.map(\.group)).sorted { $0.utf8.lexicographicallyPrecedes($1.utf8) },
            grantsAdded: next.grants.filter { !grants.contains($0) }.map(\.grantId),
            grantsRemoved: grants.filter { !next.grants.contains($0) }.map(\.grantId))
    }
}

extension ManifestContent {
    init(of pin: PhoneManifestPin) {
        self.init(identity: pin.identityKey, keyEpoch: pin.keyEpoch, phone: pin.phone, groups: pin.listed, grants: pin.grants)
    }

    init(of manifest: PhoneManifest) {
        self.init(identity: manifest.identityKey, keyEpoch: manifest.keyEpoch, phone: manifest.phones[0],
                  groups: manifest.groups, grants: manifest.grants)
    }

    init(of old: KeyManifest) {
        self.init(identity: old.identityKey, keyEpoch: old.keyEpoch, phone: nil, groups: old.groups, grants: [])
    }
}
