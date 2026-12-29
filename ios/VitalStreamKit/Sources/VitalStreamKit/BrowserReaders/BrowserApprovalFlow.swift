import CryptoKit
import Foundation

public struct BrowserApprovalProposal: Identifiable, Sendable {
    public let offer: BrowserReaderOffer
    public let request: BrowserRequestView
    public let listed: [ManifestGroupKey]
    public let words: [String]
    public var id: UUID { offer.requestId }
}

public enum BrowserApprovalFlowError: Error, Equatable, Sendable {
    case noKeys, pending, changedGroups, newCode, ended, stopped, unconfirmed
}

/// Approves and stops readers using the paired phone's manifest slot.
public struct BrowserApprovalFlow: Sendable {
    let device: any DeviceRequesting
    let userId: UUID
    let serverOrigin: String

    struct Phone: Sendable {
        let slots: any PhoneManifestSlots
        let store: PhoneRootKeyStore
        let owner: any OwnerAuthenticating
        let opener: @MainActor @Sendable () throws -> PhoneSlotSealer
        var now: @Sendable () -> Date = { .now }
        var confirmation: OwnerTimeConfirmation?

        var clock: SigningClock { SigningClock(now: now(), server: nil, confirmation: confirmation) }
    }

    var client: BrowserReaderClient { BrowserReaderClient(device: device) }
    private var sender: PhoneChange0Sender { PhoneChange0Sender(device: device, userId: userId) }
    private var head: BrowserManifestHead { BrowserManifestHead(device: device, userId: userId) }

    public func holdsKeys(slotFolder: URL) -> Bool {
        PhoneRootKeyStore.holdsKeys(folder: slotFolder, userId: userId)
    }

    public func hasPending(slotFolder: URL) throws -> Bool {
        try outbox(slotFolder).load().pending != nil
    }

    func proposal(_ text: String, slots: any PhoneManifestSlots, now: Date) async throws -> BrowserApprovalProposal {
        let offer = try BrowserReaderOffer(parsing: text)
        try offer.requireFor(server: serverOrigin, account: userId)
        guard let request = try await client.request(offer.requestId) else { throw BrowserRequestMismatch.notFound }
        try BrowserApprovalGate.verify(request, against: offer)
        guard request.expiresAtMs > CredentialGrantBuilder.ms(now) else { throw BrowserRequestMismatch.notPending }
        let pin = try await head.newest(slots, now: now, confirm: false)
        return BrowserApprovalProposal(offer: offer, request: request, listed: pin.listed, words: try offer.words())
    }

    func approve(_ proposal: BrowserApprovalProposal, choice: BrowserApprovalChoice, expiresAt: Date, phone: Phone) async throws {
        try proposal.offer.requireFor(server: serverOrigin, account: userId)
        let outbox = outbox(phone.store.folder)
        let waiting = try outbox.load()
        guard waiting.pending == nil else { throw BrowserApprovalFlowError.pending }
        guard !waiting.signedRequests.contains(proposal.id) else { throw BrowserApprovalFlowError.newCode }
        let gate = gate(phone)
        let checked = try await gate.check(proposal.offer)
        guard checked == proposal.request else { throw BrowserRequestMismatch.otherRequest }
        try await gate.authenticate()
        let pin = try await currentPin(phone)
        let clock = phone.clock
        guard checked.expiresAtMs > clock.nowMs else { throw BrowserRequestMismatch.notPending }
        let selected = proposal.listed.filter { choice.groups.contains($0.group) }
        guard !selected.isEmpty, selected.count == choice.groups.count, selected.allSatisfy(pin.listed.contains) else {
            throw BrowserApprovalFlowError.changedGroups
        }
        let keys = try await phone.store.heldKeys(pin: pin, opener: phone.opener(), groups: choice.groups)
        let pending = try outbox.begin(proposal.id) {
            try BrowserApproval.make(
                offer: proposal.offer, choice: choice, keys: keys, nowMs: clock.nowMs,
                expiresAtMs: CredentialGrantBuilder.ms(expiresAt)).uploadBody()
        }
        try await publish(pending, pin: pin, phone: phone, clock: clock, request: checked, identity: keys)
    }

    func retry(phone: Phone, requestId: UUID? = nil) async throws {
        let outbox = outbox(phone.store.folder)
        guard let pending = try outbox.load().pending else { throw BrowserApprovalFlowError.newCode }
        guard requestId == nil || pending.requestId == requestId else { throw BrowserApprovalFlowError.pending }
        let upload = try JSONDecoder().decode(BrowserApproval.Upload.self, from: pending.body)
        let (grant, _, _) = try BrowserGrantVerifier.parse(upload.grant)
        guard grant.expiresAtMs > CredentialGrantBuilder.ms(phone.now()) else {
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            throw BrowserApprovalFlowError.ended
        }
        let request = pending.listed ? nil : try await client.request(grant.requestId)
        if let request, request.state == "pending" {
            try BrowserApprovalGate.verify(request, requestId: grant.requestId, publicKey: grant.receiverKey, secret: upload.secret)
        }
        try await gate(phone).authenticate()
        let pin = try await currentPin(phone)
        try await publish(pending, pin: pin, phone: phone, clock: phone.clock, request: request)
    }

    func stop(_ id: UUID, phone: Phone) async throws {
        guard await phone.owner.authenticate(reason: "Stop this browser from reading your data") else {
            throw BrowserApprovalNotAuthenticated()
        }
        let pin = try await currentPin(phone)
        guard pin.grants.contains(where: { $0.grantId == id }) else { return }
        let keys = try await phone.store.heldKeys(pin: pin, opener: phone.opener(), groups: [])
        let next = try CredentialGrantBuilder.next(after: pin, adding: nil, dropping: [id])
        try await sender.sign(next, identityKey: keys.identityKey(), slots: phone.slots, clock: phone.clock)
    }

    private func publish(
        _ pending: BrowserApprovalOutbox.Pending, pin: PhoneManifestPin, phone: Phone, clock: SigningClock,
        request: BrowserRequestView?, identity: PhoneHeldKeys? = nil
    ) async throws {
        let outbox = outbox(phone.store.folder)
        let upload = try JSONDecoder().decode(BrowserApproval.Upload.self, from: pending.body)
        let (grant, _, _) = try BrowserGrantVerifier.parse(upload.grant)
        guard grant.requestId == pending.requestId, upload.requestId == pending.requestId else {
            throw BrowserRequestMismatch.otherRequest
        }
        let listing = ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: upload.grant)))
        guard grant.expiresAtMs > clock.nowMs else {
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            throw BrowserApprovalFlowError.ended
        }
        try requireOwnSignature(pending, grant: grant, signed: upload.grant, pin: pin, nowMs: clock.nowMs, outbox: outbox)
        guard grant.keyEpoch == pin.keyEpoch, grant.groups.allSatisfy({ group in
            pin.listed.contains { $0.group == group.group && $0.groupEpoch == group.groupEpoch }
        }) else {
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            throw BrowserApprovalFlowError.changedGroups
        }
        var listed = pending
        if !pending.listed {
            let dropped = try await list(pending, listing: listing, pin: pin, phone: phone, clock: clock, request: request, identity: identity)
            listed.listed = true
            try outbox.replace(pending, with: listed, dropped: dropped)
        } else if !pin.grants.contains(listing) {
            try outbox.replace(pending, with: nil)
            throw BrowserApprovalFlowError.newCode
        }
        try await BrowserApprovalDelivery(client: client, outbox: outbox, now: phone.now).send(listed, grant: grant)
    }

    /// A grant signed before the account was reset and set up again carries another identity key: it can never be listed.
    private func requireOwnSignature(
        _ pending: BrowserApprovalOutbox.Pending, grant: BrowserGrant, signed: Data, pin: PhoneManifestPin, nowMs: Int64,
        outbox: BrowserApprovalOutbox
    ) throws {
        do {
            _ = try BrowserGrantVerifier.verify(signed, userId: pin.userId, identityKey: pin.identityKey, nowMs: nowMs)
        } catch BrowserGrantRefusal.badSignature, BrowserGrantRefusal.otherAccount {
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            throw BrowserApprovalFlowError.newCode
        }
    }

    private func list(
        _ pending: BrowserApprovalOutbox.Pending, listing: ManifestGrant, pin: PhoneManifestPin, phone: Phone, clock: SigningClock,
        request: BrowserRequestView?, identity: PhoneHeldKeys?
    ) async throws -> [UUID] {
        let outbox = outbox(phone.store.folder)
        guard let request, request.state == "pending", request.expiresAtMs > clock.nowMs else {
            try outbox.replace(pending, with: nil, discarding: pin.grants.contains(listing) ? listing.grantId : nil)
            throw BrowserApprovalFlowError.newCode
        }
        guard !pin.grants.contains(listing) else { return [] }
        let keys: PhoneHeldKeys
        if let identity {
            keys = identity
        } else {
            keys = try await phone.store.heldKeys(pin: pin, opener: phone.opener(), groups: [])
        }
        let dropped = try outbox.load().discarded
        let next = try CredentialGrantBuilder.next(after: pin, adding: listing, dropping: dropped)
        try await sender.sign(next, identityKey: keys.identityKey(), slots: phone.slots, clock: clock)
        return dropped
    }

    private func currentPin(_ phone: Phone) async throws -> PhoneManifestPin {
        let before = try phone.slots.update(userId) { slot in
            guard case .confirmed(let pin) = slot.base else { throw BrowserApprovalFlowError.noKeys }
            return pin.counter
        }
        do {
            _ = try await sender.currentPin(phone.slots, keyStore: phone.store, now: phone.now())
        } catch DeviceSessionError.conflict {
            let reconciled = try await head.newest(phone.slots, now: phone.now(), confirm: true)
            guard reconciled.counter > before else { throw DeviceSessionError.conflict }
            _ = try await sender.currentPin(phone.slots, keyStore: phone.store, now: phone.now())
        }
        return try await head.newest(phone.slots, now: phone.now(), confirm: true)
    }

    private func gate(_ phone: Phone) -> BrowserApprovalGate {
        BrowserApprovalGate(fetch: { id in
            let request = try await client.request(id)
            if let request, request.state == "pending", request.expiresAtMs <= CredentialGrantBuilder.ms(phone.now()) {
                throw BrowserRequestMismatch.notPending
            }
            return request
        }, owner: phone.owner)
    }

    func outbox(_ folder: URL) -> BrowserApprovalOutbox {
        BrowserApprovalOutbox(folder: folder, userId: userId)
    }
}
