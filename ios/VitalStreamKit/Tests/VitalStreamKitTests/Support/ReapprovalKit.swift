import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A phone after a real move against `FakeMoveServer`, with a client key the server lists for re-approval, and what the
/// re-approval tests read back from what the phone sent.
final class ReapprovalKit {
    struct Moved {
        let prepared: PhoneMovePrepared
        let slots: FakeManifestSlots
        let store: PhoneRootKeyStore
        let pin: PhoneManifestPin
    }

    let server: FakeMoveServer
    let receiver = Curve25519.KeyAgreement.PrivateKey()
    let credentialId = UUID()
    private let fixture: SyncFixture
    private let folder = SlotFolder()
    private let deviceKey = P256.KeyAgreement.PrivateKey()

    init() throws {
        fixture = try SyncFixture()
        server = FakeMoveServer(fixture.server)
    }

    deinit {
        folder.remove()
    }

    var nowMs: Int64 { Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000) + 60_000 }

    private var signingNow: Date { Date(timeIntervalSince1970: Double(nowMs) / 1000) }

    /// An end within the key's own life: 30 days on.
    var later: Date { FakeSyncServer.now.addingTimeInterval(30 * 86_400) }

    private var reapproval: CredentialReapproval { CredentialReapproval(device: server, userId: FakeSyncServer.userId) }

    func moved() async throws -> Moved {
        let gate = ManifestGate(store: fixture.store, device: server, now: { FakeSyncServer.now })
        let flow = PhoneMoveFlow(device: server, gate: gate, record: fixture.record)
        let prepared = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        let slots = FakeManifestSlots([
            FakeSyncServer.userId: PhoneManifestSlot(base: .serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin)),
        ])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey))
        try await PhoneMoveTestKit.finishSayingYes(flow, prepared, slots: slots, keyStore: store)
        return Moved(prepared: prepared, slots: slots, store: store, pin: try confirmedPin(slots))
    }

    /// The same phone with the pin of its newest confirmed manifest.
    func refreshed(_ moved: Moved) throws -> Moved {
        Moved(prepared: moved.prepared, slots: moved.slots, store: moved.store, pin: try confirmedPin(moved.slots))
    }

    private func confirmedPin(_ slots: FakeManifestSlots) throws -> PhoneManifestPin {
        try slots.update(FakeSyncServer.userId) { slot in
            guard case .confirmed(let pin) = slot.base else { throw CredentialReapprovalError.notPhoneKeys }
            return pin
        }
    }

    /// The key as the server lists it, read through the phone's own list call.
    func listed(
        groups: [String], id: UUID? = nil, expiresAt: String = "2027-03-01T00:00:00.000+00:00", grant: Data? = nil
    ) async throws -> CredentialForPhone {
        var entry: [String: Any] = [
            "id": (id ?? credentialId).uuidString.lowercased(), "name": "Synthetic reader", "kind": "reader", "groups": groups,
            "publicKey": receiver.publicKey.rawRepresentation.base64EncodedString(), "pausedFor": "move",
            "pausedAt": "2027-01-15T00:00:00+00:00", "expiresAt": expiresAt,
        ]
        entry["grant"] = grant?.base64EncodedString()
        server.credentials.withLock { $0 = (try? JSONSerialization.data(withJSONObject: [entry])) ?? Data() }
        guard let listed = try await reapproval.list().first else { throw VectorError.missing }
        return listed
    }

    /// All eight words typed back, as an owner might: upper case, commas.
    func confirmedWords(_ entry: CredentialForPhone) throws -> ConfirmedWords {
        try CredentialWordsCheck(for: entry).confirm(try entry.words().map { $0.uppercased() }.joined(separator: ", "))
    }

    func heldKeys(_ moved: Moved, groups: Set<String>) throws -> PhoneHeldKeys {
        try moved.store.heldKeys(pin: moved.pin, opener: .software(deviceKey), groups: groups)
    }

    func records(_ moved: Moved) -> PhoneCredentialGrants {
        PhoneCredentialGrants(folder: folder.url, userId: FakeSyncServer.userId)
    }

    func proposal(_ entry: CredentialForPhone, _ moved: Moved) throws -> CredentialGrantProposal {
        try CredentialGrantBuilder.proposal(entry, pin: moved.pin, record: try records(moved).load(entry.id), nowMs: nowMs)
    }

    func approve(_ entry: CredentialForPhone, groups: [String], moved: Moved) async throws {
        try await approve(entry, words: try confirmedWords(entry), choice: CredentialGrantChoice(groups: groups, expiresAt: later), moved: moved)
    }

    // The first change 0 may ask for the date, which is answered with yes.
    func approve(_ entry: CredentialForPhone, words: ConfirmedWords, choice: CredentialGrantChoice, moved: Moved) async throws {
        let keys = try heldKeys(moved, groups: Set(choice.groups))
        try await sayingYes { clock in
            try await self.reapproval.approve(
                entry, words: words, choice: choice, keys: keys, slots: moved.slots, records: self.records(moved), clock: clock)
        }
    }

    func stop(_ entry: CredentialForPhone, moved: Moved) async throws {
        let keys = try heldKeys(moved, groups: [])
        try await sayingYes { clock in
            try await self.reapproval.stop(entry, keys: keys, slots: moved.slots, records: self.records(moved), clock: clock)
        }
    }

    /// Turns context data on as the phone does after Face ID, from the moved phone's pin.
    func turnOnContext(_ moved: Moved) async throws {
        let activation = ContextGroupsActivation(device: server, userId: FakeSyncServer.userId)
        try await sayingYes { clock in
            try await activation.turnOn(pin: moved.pin, store: moved.store, opener: .software(self.deviceKey), slots: moved.slots, clock: clock)
        }
    }

    /// What the phone sends before anything waiting in its slot: seals of keys made for groups not listed yet.
    func resendSeals(_ moved: Moved) async throws {
        try await ContextGroupsActivation(device: server, userId: FakeSyncServer.userId).resendSeals(slots: moved.slots, store: moved.store)
    }

    /// What a grant's approval or stop and turning context data on run first: what waits in the slot goes (with the seals
    /// of keys not listed yet), then the confirmed pin.
    func currentPin(_ moved: Moved) async throws -> PhoneManifestPin {
        try await PhoneChange0Sender(device: server, userId: FakeSyncServer.userId).currentPin(moved.slots, keyStore: moved.store, now: signingNow)
    }

    /// A new kit's first step after Face ID: what waits in the slot goes, then every key of the epoch is opened.
    func prepareKit(_ moved: Moved) async throws -> PhoneKitRenewalPrepared {
        try await PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
            .prepare(slots: moved.slots, keyStore: moved.store, opener: { .software(self.deviceKey) }, now: signingNow)
    }

    /// Every key of the stored epoch, as a new kit opens them.
    func allKeys(_ moved: Moved) throws -> KeyHandoffKeys {
        try moved.store.allKeys(pin: moved.pin, opener: .software(deviceKey))
    }

    /// The seals of the seal upload `index`.
    func seals(_ index: Int) throws -> [PhoneMoveSeal] {
        guard let body = server.sealUploads.withLock({ $0.count > index ? $0[index] : nil }) else { throw VectorError.missing }
        return try JSONDecoder().decode([String: [PhoneMoveSeal]].self, from: body)["seals"] ?? []
    }

    /// The grant upload `index`: the grant, checked with the phone's identity key, its bytes, and its wraps.
    func upload(_ index: Int, pin: PhoneManifestPin) throws -> (CredentialGrant, Data, [[String: Any]]) {
        let upload = try object(server.grantUploads.withLock { $0.count > index ? $0[index] : nil })
        let signed = try bytes(upload["grant"])
        let grant = try CredentialGrant.verify(signed, userId: FakeSyncServer.userId, identityKey: pin.identityKey, nowMs: nowMs)
        return (grant, signed, upload["wraps"] as? [[String: Any]] ?? [])
    }

    /// The last manifest of the manifest upload `index`.
    func manifest(_ index: Int) throws -> PhoneManifest {
        let upload = try object(server.manifestUploads.withLock { $0.count > index ? $0[index] : nil })
        return try SignedPhoneManifest(parsing: try bytes((upload["manifests"] as? [Any])?.last)).manifest
    }

    /// What `wrap` opens to with the client's key.
    func open(_ wrap: [String: Any], grant: CredentialGrant) throws -> Data {
        guard let group = wrap["group"] as? String, let epoch = wrap["groupEpoch"] as? Int,
              let wrapId = (wrap["wrapId"] as? String).flatMap(UUID.init(uuidString:))
        else { throw VectorError.missing }
        let info = try BrowserGrantWrap.info(
            userId: FakeSyncServer.userId, wrapId: wrapId, grantId: grant.credentialId, keyEpoch: grant.keyEpoch, group: group,
            groupEpoch: Int64(epoch))
        return try VS1HPKE.open(HPKESealed(encapsulatedKey: try bytes(wrap["enc"]), ciphertext: try bytes(wrap["ciphertext"])), with: receiver, info: info)
    }

    /// A grant for `entry` signed by a key the phone never held, as a server could make one.
    func forgedGrant(for entry: CredentialForPhone) throws -> Data {
        try CredentialGrant(
            userId: FakeSyncServer.userId, grantId: UUID(), keyEpoch: 2, receiverKey: entry.publicKey,
            groups: [ManifestGroupKey(group: "activity", groupEpoch: 2, publicKey: Data())], credentialId: entry.id,
            issuedAtMs: nowMs, expiresAtMs: nowMs + 86_400_000).signed(by: Curve25519.Signing.PrivateKey())
    }

    private func sayingYes(_ run: (SigningClock) async throws -> Void) async throws {
        let now = Date(timeIntervalSince1970: Double(nowMs) / 1000)
        do {
            try await run(SigningClock(now: now, server: now))
        } catch PhoneManifestSigningError.askOwner(let asked) {
            try await run(SigningClock(now: now, server: now, confirmation: asked.answered(atMs: nowMs)))
        }
    }

    private func object(_ data: Data?) throws -> [String: Any] {
        guard let data, let object = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw VectorError.missing }
        return object
    }

    private func bytes(_ value: Any?) throws -> Data {
        guard let text = value as? String, let data = Data(base64Encoded: text) else { throw VectorError.missing }
        return data
    }
}
