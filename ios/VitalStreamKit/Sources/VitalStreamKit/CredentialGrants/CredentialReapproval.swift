import CryptoKit
import Foundation
import LocalAuthentication

/// The phone re-approves an API reader or webhook key after the move to phone keys, or after its own key change, and
/// stops one it approved (docs/phone-keys.md). The server only lists keys: the owner first types back the key's eight
/// words from the client tool (`CredentialWordsCheck`), sees the groups and end (`proposal`, bounded by the phone's own
/// earlier grant), and Face ID opens only the keys of the chosen groups. The phone then signs a grant for exactly that key,
/// lists it in the next change 0 manifest in place of its own earlier grants for the key, sends the manifest, and then the
/// grant and wraps.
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

    /// What to show before approving `entry`: the groups and end, and what the phone granted before.
    public func proposal(for entry: CredentialForPhone, slotFolder: URL, protectedDataAvailable: Bool) async throws -> CredentialGrantProposal {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let record = try PhoneCredentialGrants(folder: slotFolder, userId: userId).load(entry.id)
        return try CredentialGrantBuilder.proposal(
            entry, pin: try await currentPin(slots, slotFolder: slotFolder, now: Date()), record: record, nowMs: CredentialGrantBuilder.ms(Date()))
    }

    /// Approves `entry` for `choice`, after the owner confirmed its words; `owner` is an evaluated Face ID context. The
    /// first manifest of a run may ask for the date: it throws `askOwner(question)`; on a yes call again with the answer.
    public func approve(
        _ entry: CredentialForPhone, words: ConfirmedWords, choice: CredentialGrantChoice, slotFolder: URL,
        protectedDataAvailable: Bool, owner: LAContext, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try await currentPin(slots, slotFolder: slotFolder, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let keys = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).heldKeys(pin: pin, opener: opener, groups: Set(choice.groups))
        try await approve(
            entry, words: words, choice: choice, keys: keys, slots: slots,
            records: PhoneCredentialGrants(folder: slotFolder, userId: userId),
            clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    /// Stops a key this phone approved: the next change 0 leaves its grant out, and the server pauses the key.
    public func stop(
        _ entry: CredentialForPhone, slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try await currentPin(slots, slotFolder: slotFolder, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let keys = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).heldKeys(pin: pin, opener: opener, groups: [])
        try await stop(
            entry, keys: keys, slots: slots, records: PhoneCredentialGrants(folder: slotFolder, userId: userId),
            clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    func approve(
        _ entry: CredentialForPhone, words: ConfirmedWords, choice: CredentialGrantChoice, keys: PhoneHeldKeys,
        slots: any PhoneManifestSlots, records: PhoneCredentialGrants, clock: SigningClock
    ) async throws {
        guard words.credentialId == entry.id, words.publicKey == entry.publicKey else { throw CredentialReapprovalError.wordsDoNotMatch }
        let pin = keys.pin
        var record = try records.load(entry.id)
        if let waiting = record.pending {
            if pin.grants.contains(try CredentialGrantBuilder.listing(waiting.grant)) {
                return try await upload(waiting, entry.id, &record, records)
            }
            record.pending = nil
            try records.save(entry.id, record)
        }
        try CredentialGrantBuilder.check(choice, entry, pin: pin, record: record, nowMs: clock.nowMs)
        let (grant, wraps) = try CredentialGrantBuilder.grant(entry, choice, keys: keys, nowMs: clock.nowMs)
        let dropping = CredentialGrantBuilder.listedIds(record, pin: pin)
        let waiting = PendingCredentialGrant(grant: try grant.signed(by: try keys.identityKey()), wraps: wraps)
        record.pending = waiting
        try records.save(entry.id, record)
        let listing = try CredentialGrantBuilder.listing(waiting.grant)
        try await sign(try CredentialGrantBuilder.next(after: pin, adding: listing, dropping: dropping), keys: keys, slots: slots, clock: clock)
        record.refused.removeAll { dropping.contains($0) }
        try await upload(waiting, entry.id, &record, records)
    }

    func stop(
        _ entry: CredentialForPhone, keys: PhoneHeldKeys, slots: any PhoneManifestSlots, records: PhoneCredentialGrants,
        clock: SigningClock
    ) async throws {
        var record = try records.load(entry.id)
        let dropping = CredentialGrantBuilder.listedIds(record, pin: keys.pin)
        guard !dropping.isEmpty else { throw CredentialReapprovalError.notGranted }
        try await sign(try CredentialGrantBuilder.next(after: keys.pin, adding: nil, dropping: dropping), keys: keys, slots: slots, clock: clock)
        (record.pending, record.refused) = (nil, [])
        try records.save(entry.id, record)
    }

    // The server took it: it is the phone's grant now. It refused it: never sent again, but its id is kept so that "Stop"
    // can still drop it from the manifest. Anything else (no answer) leaves it waiting, to send again.
    private func upload(
        _ waiting: PendingCredentialGrant, _ credentialId: UUID, _ record: inout PhoneCredentialGrant, _ records: PhoneCredentialGrants
    ) async throws {
        let body = CredentialGrantUploadBody(credentialId: credentialId, grant: waiting.grant, wraps: waiting.wraps)
        do {
            _ = try await device.send("sync/v1/credential-grants", method: "POST", body: try JSONEncoder().encode(body))
        } catch APIError.status(let status) where (400..<500).contains(status) {
            record.refused.append(try CredentialGrantBuilder.listing(waiting.grant).grantId)
            record.pending = nil
            try records.save(credentialId, record)
            throw CredentialReapprovalError.refusedByServer(status)
        }
        (record.granted, record.pending) = (waiting.grant, nil)
        try records.save(credentialId, record)
    }

    private func sign(_ manifest: PhoneManifest, keys: PhoneHeldKeys, slots: any PhoneManifestSlots, clock: SigningClock) async throws {
        let signed = try PhoneManifestSigner.sign(manifest, identityKey: try keys.identityKey(), slots: slots, clock: clock)
        try await sendManifests([signed])
        try PhoneManifestSigner.confirm(signed, userId: userId, slots: slots, now: clock.now)
    }

    // What waits in the slot goes first; then the newest confirmed manifest is what the next one builds on.
    private func currentPin(_ slots: any PhoneManifestSlots, slotFolder: URL, now: Date) async throws -> PhoneManifestPin {
        // A new kit's change of keys is never flushed here: only the server's head decides it.
        let settled = try await PhoneKeyChangeSettlement.settle(
            userId: userId, slots: slots, keyStore: try .secureEnclave(folder: slotFolder), device: device, now: now)
        guard settled != .waiting else {
            throw CredentialReapprovalError.newKitWaiting
        }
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
