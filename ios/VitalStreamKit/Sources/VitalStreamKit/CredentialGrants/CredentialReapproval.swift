import CryptoKit
import Foundation
import LocalAuthentication

/// The phone re-approves an API reader or webhook key after the move to phone keys, or after its own key change
/// (docs/phone-keys.md): it signs a credential grant for exactly the key the server lists, wraps each group key of its
/// newest manifest to that key, lists the grant in the next change 0 manifest, sends that manifest, and then the grant
/// and wraps. The screen shows the key's eight words first, and asks for Face ID, which opens the keys.
public struct CredentialReapproval: Sendable {
    private let device: any DeviceRequesting
    private let userId: UUID

    public init(device: any DeviceRequesting, userId: UUID) {
        self.device = device
        self.userId = userId
    }

    /// The keys the server lists for re-approval; none while it holds the account's keys (404).
    public func list() async throws -> [CredentialForPhone] {
        do {
            return try JSONDecoder().decode(
                [CredentialForPhone].self, from: try await device.send("sync/v1/credential-grants", method: "GET", body: nil))
        } catch APIError.status(404) {
            return []
        }
    }

    /// Approves `entry` with the keys `owner` opens (an evaluated Face ID context). The phone's first manifest of a run may
    /// ask for the date: it throws `askOwner(question)`; on a yes call again with `question.answered(atMs:)`.
    public func approve(
        _ entry: CredentialForPhone, slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try await currentPin(slots, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let keys = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).heldKeys(pin: pin, opener: opener)
        try await approve(entry, keys: keys, slots: slots, clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    /// As the public `approve`, with the opened keys, the slot and the clock given.
    func approve(_ entry: CredentialForPhone, keys: PhoneHeldKeys, slots: any PhoneManifestSlots, clock: SigningClock) async throws {
        let (grant, wraps) = try Self.grant(for: entry, keys: keys, nowMs: clock.nowMs)
        let identity = try keys.identityKey()
        let signedGrant = try grant.signed(by: identity)
        let listing = ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signedGrant)))
        let signed = try PhoneManifestSigner.sign(
            try Self.next(after: keys.pin, adding: listing), identityKey: identity, slots: slots, clock: clock)
        try await sendManifests([signed])
        try PhoneManifestSigner.confirm(signed, userId: userId, slots: slots, now: clock.now)
        let body = CredentialGrantUploadBody(credentialId: entry.id, grant: signedGrant, wraps: wraps)
        _ = try await device.send("sync/v1/credential-grants", method: "POST", body: try JSONEncoder().encode(body))
    }

    /// The grant for exactly the listed key and groups, at the epochs of the newest manifest, and each group key wrapped.
    static func grant(for entry: CredentialForPhone, keys: PhoneHeldKeys, nowMs: Int64) throws -> (CredentialGrant, [BrowserGrantWrap]) {
        let chosen = keys.listed.filter { entry.groups.contains($0.group) }.sorted { $0.group.utf8.lexicographicallyPrecedes($1.group.utf8) }
        guard !chosen.isEmpty, chosen.count == Set(entry.groups).count else {
            throw CredentialReapprovalError.groupNotListed
        }
        let lastMs = nowMs + CredentialGrant.maxLifetimeMs
        let expiresMs = entry.expiresAtDate.map { min(Int64($0.timeIntervalSince1970 * 1000), lastMs) } ?? lastMs
        let grant = CredentialGrant(
            userId: keys.accountId, grantId: UUID(), keyEpoch: keys.keyEpoch, receiverKey: entry.publicKey,
            groups: chosen.map { ManifestGroupKey(group: $0.group, groupEpoch: $0.groupEpoch, publicKey: Data()) },
            credentialId: entry.id, issuedAtMs: nowMs, expiresAtMs: expiresMs)
        let wraps = try chosen.map { listed in
            let key = try keys.groupKey(listed.group, epoch: listed.groupEpoch)
            guard key.publicKey.rawRepresentation == listed.publicKey else { throw VS1Error.unacceptableKey }
            return try BrowserGrantWrap.seal(key, for: grant, group: listed.group, groupEpoch: listed.groupEpoch)
        }
        return (grant, wraps)
    }

    /// The change 0 after `pin`: the same keys, phone and groups, with `listing` among the grants (ids ascending).
    static func next(after pin: PhoneManifestPin, adding listing: ManifestGrant) throws -> PhoneManifest {
        let grants = (pin.grants + [listing]).sorted {
            Array($0.grantId.networkBytes).lexicographicallyPrecedes(Array($1.grantId.networkBytes))
        }
        guard grants.count <= PhoneManifest.maxGrants else {
            throw CredentialReapprovalError.tooManyGrants
        }
        return PhoneManifest(
            userId: pin.userId, keyEpoch: pin.keyEpoch, counter: pin.counter + 1, signedAtMs: pin.signedAtMs,
            previousHash: pin.manifestHash, change: .none, identityKey: pin.identityKey, signingPhoneId: pin.phone.phoneId,
            phones: [pin.phone], groups: pin.listed, grants: grants)
    }

    // What waits in the slot goes first; then the newest confirmed manifest is what the next one builds on.
    private func currentPin(_ slots: any PhoneManifestSlots, now: Date) async throws -> PhoneManifestPin {
        let waiting = try PhoneManifestOutbox.waiting(userId: userId, slots: slots, now: now)
        if let last = waiting.last {
            try await sendManifests(waiting)
            try PhoneManifestSigner.confirm(last, userId: userId, slots: slots, now: now)
        }
        return try slots.update(userId) { slot in
            guard case .confirmed(let pin) = slot.base, slot.unconfirmed.isEmpty else {
                throw CredentialReapprovalError.notPhoneKeys
            }
            return pin
        }
    }

    private func sendManifests(_ manifests: [Data]) async throws {
        let body = try JSONEncoder().encode(["manifests": manifests])
        _ = try await device.send("sync/v1/phone-manifest", method: "POST", body: body)
    }
}
