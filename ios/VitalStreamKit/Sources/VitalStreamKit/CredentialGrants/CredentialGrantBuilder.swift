import CryptoKit
import Foundation

/// The parts of a re-approval that need no server: the phone's own earlier grant for a key (only one its newest manifest
/// lists, signed by its identity key, for that very key), what to propose, whether a choice stays within it, the grant and
/// its wraps, and the next change 0 manifest with the key's listing replaced.
enum CredentialGrantBuilder {
    static let dayMs: Int64 = 86_400_000

    /// The earlier grant this phone signed for `entry` and the server took, from its own records, while its newest manifest
    /// lists it. The server's copy is only compared: if it has one that is not the phone's, nothing is approved.
    static func earlier(_ entry: CredentialForPhone, pin: PhoneManifestPin, record: PhoneCredentialGrant) throws -> GrantFields? {
        if let server = entry.grant, server != record.granted {
            throw CredentialReapprovalError.serverDisagrees
        }
        guard let signed = record.granted,
              let (fields, body, signature) = try? GrantFields.parse(signed, kind: CredentialGrant.kind),
              Ed25519Signature.isValid(signature, of: body, publicKey: pin.identityKey),
              fields.userId == pin.userId, fields.subjectId == entry.id, fields.receiverKey == entry.publicKey,
              (fields.access == CredentialGrant.writeAccess) == entry.isWriter,
              pin.grants.contains(ManifestGrant(grantId: fields.grantId, hash: Data(SHA256.hash(data: signed))))
        else {
            return nil
        }
        return fields
    }

    /// The ids of this phone's grants for the key that its newest manifest still lists: taken, waiting or refused.
    static func listedIds(_ record: PhoneCredentialGrant, pin: PhoneManifestPin) -> [UUID] {
        let own = [record.granted, record.pending?.grant].compactMap { $0 }.compactMap { try? listing($0).grantId } + record.refused
        return own.filter { id in pin.grants.contains { $0.grantId == id } }
    }

    static func proposal(
        _ entry: CredentialForPhone, pin: PhoneManifestPin, record: PhoneCredentialGrant, nowMs: Int64
    ) throws -> CredentialGrantProposal {
        guard let credentialExpiry = entry.expiresAtDate else { throw CredentialReapprovalError.unreadableExpiry }
        let latestMs = min(ms(credentialExpiry), nowMs + CredentialGrant.maxLifetimeMs)
        guard latestMs > nowMs + dayMs / 24 else { throw CredentialReapprovalError.lifetime }
        let available = Set(entry.groups).intersection(pin.listed.map(\.group)).sorted()
        let earlier = try earlier(entry, pin: pin, record: record)
        let earlierGroups = earlier.map { Set($0.groups.map(\.group)) }
        let groups = earlierGroups.map { previous in available.filter(previous.contains) } ?? available
        guard !groups.isEmpty else { throw CredentialReapprovalError.groupNotListed }
        return CredentialGrantProposal(
            groups: groups, expiresAt: date(min(earlier?.expiresAtMs ?? latestMs, latestMs)),
            earlierGroups: earlier?.groups.map(\.group), earlierExpiresAt: earlier.map { date($0.expiresAtMs) },
            addableGroups: earlierGroups.map { previous in available.filter { !previous.contains($0) } } ?? [],
            latestExpiresAt: date(latestMs), canStop: !listedIds(record, pin: pin).isEmpty,
            stopNotApplied: record.stopAskedAt != nil && !listedIds(record, pin: pin).isEmpty)
    }

    /// Throws unless `choice` reads only groups the key reads and the manifest lists, ends within the key's own life and
    /// 366 days, and stays within the earlier grant unless the owner widened it.
    static func check(
        _ choice: CredentialGrantChoice, _ entry: CredentialForPhone, pin: PhoneManifestPin, record: PhoneCredentialGrant, nowMs: Int64
    ) throws {
        let readable = Set(entry.groups).intersection(pin.listed.map(\.group))
        guard !choice.groups.isEmpty, Set(choice.groups).isSubset(of: readable) else { throw CredentialReapprovalError.groupNotListed }
        // A write client writes all of its groups: its grant names exactly those.
        guard !entry.isWriter || Set(choice.groups) == Set(entry.groups) else { throw CredentialReapprovalError.groupNotListed }
        guard let credentialExpiry = entry.expiresAtDate else { throw CredentialReapprovalError.unreadableExpiry }
        let endMs = ms(choice.expiresAt)
        guard endMs > nowMs, endMs <= ms(credentialExpiry), endMs <= nowMs + CredentialGrant.maxLifetimeMs else {
            throw CredentialReapprovalError.lifetime
        }
        if let earlier = try earlier(entry, pin: pin, record: record), !choice.widened {
            guard Set(choice.groups).isSubset(of: earlier.groups.map(\.group)), endMs <= earlier.expiresAtMs else {
                throw CredentialReapprovalError.widensWithoutOwner
            }
        }
    }

    /// The grant for exactly the listed key and the chosen groups at the manifest's epochs, and each group key wrapped.
    static func grant(
        _ entry: CredentialForPhone, _ choice: CredentialGrantChoice, keys: PhoneHeldKeys, nowMs: Int64
    ) throws -> (CredentialGrant, [BrowserGrantWrap]) {
        let chosen = keys.listed.filter { choice.groups.contains($0.group) }.sorted { $0.group.utf8.lexicographicallyPrecedes($1.group.utf8) }
        guard chosen.count == Set(choice.groups).count else { throw CredentialReapprovalError.groupNotListed }
        let grant = CredentialGrant(
            userId: keys.accountId, grantId: UUID(), keyEpoch: keys.keyEpoch, receiverKey: entry.publicKey,
            groups: chosen.map { ManifestGroupKey(group: $0.group, groupEpoch: $0.groupEpoch, publicKey: Data()) },
            credentialId: entry.id, issuedAtMs: nowMs, expiresAtMs: ms(choice.expiresAt),
            access: entry.isWriter ? CredentialGrant.writeAccess : BrowserGrant.access)
        // A write client is given no group key: it only signs what it writes.
        guard !entry.isWriter else { return (grant, []) }
        let wraps = try chosen.map { listed in
            let key = try keys.groupKey(listed.group, epoch: listed.groupEpoch)
            guard key.publicKey.rawRepresentation == listed.publicKey else { throw VS1Error.unacceptableKey }
            return try BrowserGrantWrap.seal(key, for: grant, group: listed.group, groupEpoch: listed.groupEpoch)
        }
        return (grant, wraps)
    }

    /// The change 0 after `pin`: the same keys, phone and groups; `dropping` leave the grants list, `adding` joins it.
    static func next(after pin: PhoneManifestPin, adding listing: ManifestGrant?, dropping: [UUID]) throws -> PhoneManifest {
        let grants = (pin.grants.filter { !dropping.contains($0.grantId) } + (listing.map { [$0] } ?? [])).sorted {
            Array($0.grantId.networkBytes).lexicographicallyPrecedes(Array($1.grantId.networkBytes))
        }
        guard grants.count <= PhoneManifest.maxGrants else { throw CredentialReapprovalError.tooManyGrants }
        return PhoneManifest(
            userId: pin.userId, keyEpoch: pin.keyEpoch, counter: pin.counter + 1, signedAtMs: pin.signedAtMs,
            previousHash: pin.manifestHash, change: .none, identityKey: pin.identityKey, signingPhoneId: pin.phone.phoneId,
            phones: [pin.phone], groups: pin.listed, grants: grants)
    }

    /// The manifest's entry for a signed grant.
    static func listing(_ signed: Data) throws -> ManifestGrant {
        ManifestGrant(grantId: try GrantFields.parse(signed, kind: CredentialGrant.kind).0.grantId, hash: Data(SHA256.hash(data: signed)))
    }

    static func ms(_ date: Date) -> Int64 { Int64((date.timeIntervalSince1970 * 1000).rounded(.down)) }

    static func date(_ ms: Int64) -> Date { Date(timeIntervalSince1970: Double(ms) / 1000) }
}
