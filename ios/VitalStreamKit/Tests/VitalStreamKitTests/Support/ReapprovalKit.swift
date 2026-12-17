import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A phone after its setup against `FakeMoveServer` (a genesis, `GenesisKit`), with a client key the server lists for
/// re-approval, and what the re-approval tests read back from what the phone sent.
final class ReapprovalKit {
    struct Held {
        let plan: PhoneMovePlan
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

    func held() async throws -> Held {
        let genesis = try await GenesisKit.make(server: server, phoneId: fixture.record.deviceId, folder: folder, deviceKey: deviceKey)
        return Held(plan: genesis.plan, slots: genesis.slots, store: genesis.store, pin: try confirmedPin(genesis.slots))
    }

    /// The same phone with the pin of its newest confirmed manifest.
    func refreshed(_ held: Held) throws -> Held {
        Held(plan: held.plan, slots: held.slots, store: held.store, pin: try confirmedPin(held.slots))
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

    func heldKeys(_ held: Held, groups: Set<String>) throws -> PhoneHeldKeys {
        try held.store.heldKeys(pin: held.pin, opener: .software(deviceKey), groups: groups)
    }

    func records(_ held: Held) -> PhoneCredentialGrants {
        PhoneCredentialGrants(folder: folder.url, userId: FakeSyncServer.userId)
    }

    func proposal(_ entry: CredentialForPhone, _ held: Held) throws -> CredentialGrantProposal {
        try CredentialGrantBuilder.proposal(entry, pin: held.pin, record: try records(held).load(entry.id), nowMs: nowMs)
    }

    func approve(_ entry: CredentialForPhone, groups: [String], held: Held) async throws {
        try await approve(entry, words: try confirmedWords(entry), choice: CredentialGrantChoice(groups: groups, expiresAt: later), held: held)
    }

    // The first change 0 may ask for the date, which is answered with yes.
    func approve(_ entry: CredentialForPhone, words: ConfirmedWords, choice: CredentialGrantChoice, held: Held) async throws {
        let keys = try heldKeys(held, groups: Set(choice.groups))
        try await sayingYes { clock in
            try await self.reapproval.approve(
                entry, words: words, choice: choice, keys: keys, slots: held.slots, records: self.records(held), clock: clock)
        }
    }

    func stop(_ entry: CredentialForPhone, held: Held) async throws {
        let keys = try heldKeys(held, groups: [])
        try await sayingYes { clock in
            try await self.reapproval.stop(entry, keys: keys, slots: held.slots, records: self.records(held), clock: clock)
        }
    }

    /// Turns context data on as the phone does after Face ID, from the held phone's pin.
    func turnOnContext(_ held: Held) async throws {
        let activation = ContextGroupsActivation(device: server, userId: FakeSyncServer.userId)
        try await sayingYes { clock in
            try await activation.turnOn(pin: held.pin, store: held.store, opener: .software(self.deviceKey), slots: held.slots, clock: clock)
        }
    }

    /// What the phone sends before anything waiting in its slot: seals of keys made for groups not listed yet.
    func resendSeals(_ held: Held) async throws {
        try await ContextGroupsActivation(device: server, userId: FakeSyncServer.userId).resendSeals(slots: held.slots, store: held.store)
    }

    /// What a grant's approval or stop and turning context data on run first: what waits in the slot goes (with the seals
    /// of keys not listed yet), then the confirmed pin.
    func currentPin(_ held: Held) async throws -> PhoneManifestPin {
        try await PhoneChange0Sender(device: server, userId: FakeSyncServer.userId).currentPin(held.slots, keyStore: held.store, now: signingNow)
    }

    /// A new kit's first step after Face ID: what waits in the slot goes, then every key of the epoch is opened.
    func prepareKit(_ held: Held) async throws -> PhoneKitRenewalPrepared {
        try await PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
            .prepare(slots: held.slots, keyStore: held.store, opener: { .software(self.deviceKey) }, now: signingNow)
    }

    /// Every key of the stored epoch, as a new kit opens them.
    func allKeys(_ held: Held) throws -> KeyHandoffKeys {
        try held.store.allKeys(pin: held.pin, opener: .software(deviceKey))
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
