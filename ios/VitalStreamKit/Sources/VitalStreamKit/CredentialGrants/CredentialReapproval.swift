import CryptoKit
import Foundation
import LocalAuthentication

/// The phone re-approves an API reader or webhook key after the move to phone keys, or after its own key change, and
/// stops one it approved (docs/phone-keys.md). The server only lists keys: the owner first types back two of the key's
/// words from the client tool (`CredentialWordsCheck`), sees the groups and end (`proposal`), and Face ID opens only the
/// keys of the chosen groups. The phone then signs a grant for exactly that key, lists it in the next change 0 manifest in
/// place of the key's earlier grant, sends the manifest, and then the grant and wraps.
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
        return try CredentialGrantBuilder.proposal(entry, pin: try await currentPin(slots, now: Date()), nowMs: CredentialGrantBuilder.ms(Date()))
    }

    /// Approves `entry` for `choice`, after the owner confirmed its words; `owner` is an evaluated Face ID context. The
    /// first manifest of a run may ask for the date: it throws `askOwner(question)`; on a yes call again with the answer.
    public func approve(
        _ entry: CredentialForPhone, words: ConfirmedWords, choice: CredentialGrantChoice, slotFolder: URL,
        protectedDataAvailable: Bool, owner: LAContext, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try await currentPin(slots, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let keys = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).heldKeys(pin: pin, opener: opener, groups: Set(choice.groups))
        try await approve(
            entry, words: words, choice: choice, keys: keys, slots: slots,
            pending: PendingCredentialGrants(folder: slotFolder, userId: userId),
            clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    /// Stops a key this phone approved: the next change 0 leaves its grant out, and the server pauses the key.
    public func stop(
        _ entry: CredentialForPhone, slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try await currentPin(slots, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let keys = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).heldKeys(pin: pin, opener: opener, groups: [])
        try await stop(entry, keys: keys, slots: slots, clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    func approve(
        _ entry: CredentialForPhone, words: ConfirmedWords, choice: CredentialGrantChoice, keys: PhoneHeldKeys,
        slots: any PhoneManifestSlots, pending: PendingCredentialGrants, clock: SigningClock
    ) async throws {
        guard words.credentialId == entry.id, words.publicKey == entry.publicKey else { throw CredentialReapprovalError.wordsDoNotMatch }
        let pin = keys.pin
        if let waiting = try pending.load(entry.id) {
            if pin.grants.contains(try CredentialGrantBuilder.listing(waiting.grant)) {
                try await upload(waiting)
                return try pending.remove(entry.id)
            }
            try pending.remove(entry.id)
        }
        try CredentialGrantBuilder.check(choice, entry, pin: pin, nowMs: clock.nowMs)
        let (grant, wraps) = try CredentialGrantBuilder.grant(entry, choice, keys: keys, nowMs: clock.nowMs)
        let waiting = PendingCredentialGrant(credentialId: entry.id, grant: try grant.signed(by: try keys.identityKey()), wraps: wraps)
        try pending.save(waiting)
        let earlier = CredentialGrantBuilder.earlier(entry, pin: pin)?.grantId
        try await sign(try CredentialGrantBuilder.next(after: pin, adding: try CredentialGrantBuilder.listing(waiting.grant), dropping: earlier),
                       keys: keys, slots: slots, clock: clock)
        try await upload(waiting)
        try pending.remove(entry.id)
    }

    func stop(_ entry: CredentialForPhone, keys: PhoneHeldKeys, slots: any PhoneManifestSlots, clock: SigningClock) async throws {
        guard let earlier = CredentialGrantBuilder.earlier(entry, pin: keys.pin) else { throw CredentialReapprovalError.notGranted }
        try await sign(try CredentialGrantBuilder.next(after: keys.pin, adding: nil, dropping: earlier.grantId), keys: keys, slots: slots, clock: clock)
    }

    private func sign(_ manifest: PhoneManifest, keys: PhoneHeldKeys, slots: any PhoneManifestSlots, clock: SigningClock) async throws {
        let signed = try PhoneManifestSigner.sign(manifest, identityKey: try keys.identityKey(), slots: slots, clock: clock)
        try await sendManifests([signed])
        try PhoneManifestSigner.confirm(signed, userId: userId, slots: slots, now: clock.now)
    }

    private func upload(_ waiting: PendingCredentialGrant) async throws {
        let body = CredentialGrantUploadBody(credentialId: waiting.credentialId, grant: waiting.grant, wraps: waiting.wraps)
        _ = try await device.send("sync/v1/credential-grants", method: "POST", body: try JSONEncoder().encode(body))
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
