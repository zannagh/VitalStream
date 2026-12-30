import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A new phone enrolled as the recovery device of the fixture account, with everything it keeps: its credentials, slot
/// folder and key store. It recovers with the lost phone's kit, or takes over from the old phone.
@MainActor
struct RecoveredPhoneKit {
    let folder = SlotFolder()
    let credentials = InMemoryCredentialStore()
    let queueSigning = Curve25519.Signing.PrivateKey()
    let memory: RecoveryMemory
    private let suite: String
    private let oldFolder = SlotFolder()
    private let deviceId = UUID()

    init() {
        suite = "RecoveredPhoneKit.\(UUID().uuidString)"
        memory = RecoveryMemory(defaults: UserDefaults(suiteName: suite)!)
    }

    func remove() {
        UserDefaults.standard.removePersistentDomain(forName: suite)
        folder.remove()
        oldFolder.remove()
    }

    /// What the old phone holds: its setup and one new kit after it.
    func lostPhone() async throws -> Genesis {
        try await GenesisKit.renewed(
            server: FakeMoveServer(FakeSyncServer()), phoneId: UUID(), folder: oldFolder, deviceKey: P256.KeyAgreement.PrivateKey())
    }

    /// The pairing the recovery QR's enrolment stores; an earlier version kept neither the account nor the server's key.
    func enrolled(byEarlierVersion: Bool = false) throws -> PairingRecord {
        let fingerprint = try Fingerprint.of(queueSigning.publicKey.rawRepresentation, role: .queueSigning)
        let record = PairingRecord(
            server: ServerAddress("https://vitalstream.test")!, deviceId: deviceId, identityKeyFingerprint: Data(),
            queueSigningKeyFingerprint: byEarlierVersion ? Data() : fingerprint, pairedAt: FakeSyncServer.now,
            accountId: byEarlierVersion ? nil : FakeSyncServer.userId, awaitsRecovery: byEarlierVersion ? nil : true)
        try credentials.save(Data(repeating: 9, count: 32), in: .deviceKey)
        try credentials.save(DeviceSecret.random().bytes, in: .deviceSecret)
        try credentials.save(try JSONEncoder().encode(record), in: .pairing)
        return record
    }

    /// The app after a restart.
    func restarted() -> PairingStore {
        let store = unloaded()
        store.load()
        return store
    }

    /// The app after a restart, before it read what is stored.
    func unloaded() -> PairingStore {
        PairingStore(
            credentials: credentials, owner: StubAuthorizers(), device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"),
            recoveryMemory: memory, now: { FakeSyncServer.now })
    }

    /// The app is opened and looks where the recovery stands.
    func finish(_ server: FakeRecoveryServer) async throws -> PairingState {
        let store = restarted()
        try await store.finishRecovery(flow: PhoneRecoveryFlow(device: server), slots: try folder.store())
        return store.state
    }

    /// What the recovery screen shows when the app is opened, and the pairing after it.
    func open(_ server: FakeRecoveryServer, onTap: Bool = true) async -> (look: RecoveryLook, state: PairingState) {
        let store = restarted()
        let look = await store.lookAtRecovery(flow: PhoneRecoveryFlow(device: server), onTap: onTap) { try folder.store() }
        return (look, store.state)
    }

    /// The keys a sync of the stored pairing uses.
    func syncKeys(_ server: FakeRecoveryServer) async throws -> SyncKeys {
        let record = try JSONDecoder().decode(PairingRecord.self, from: try #require(try credentials.read(.pairing)))
        let slots = folder
        let engine = SyncEngine(
            store: credentials, device: server, source: FakeHealthSource([:]), states: MemoryStateStore(),
            now: { FakeSyncServer.now }, phoneKeys: PhoneSyncKeySource(folder: folder.url) { try slots.store() }, wait: { _ in })
        return try await engine.syncKeys(for: record)
    }

    /// Sends the recovery through `store` (the app after a restart by default); the signed change 4.
    func requestRecovery(
        _ held: Genesis, server: FakeRecoveryServer, record: PairingRecord, through store: PairingStore? = nil
    ) async throws -> Data {
        let store = store ?? restarted()
        let flow = PhoneRecoveryFlow(device: server)
        let prepared = try await flow.prepare(
            code: held.plan.keys.recoveryCode, phoneId: record.deviceId, minKeyEpoch: held.plan.manifest.keyEpoch,
            minCounter: held.plan.manifest.counter, now: FakeSyncServer.now)
        try FilePhoneManifestSlots.prepare(folder.url)
        let slots = try folder.store()
        try PhoneRecoveryFlow.startSlot(prepared, in: slots)
        let typed = Self.typed(prepared.recoveryCode, prepared.groupsToTypeBack)
        try await sayingYes { clock in
            _ = try await store.sendingInRecovery {
                try await flow.request(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock)
            }
        }
        return try Self.manifest(of: try #require(server.requests.withLock { $0.last }))
    }

    /// The old phone hands over and this one takes over; the signed change 3.
    func takeOver(
        _ held: Genesis, server: FakeHandoffServer, record: PairingRecord, reportsLostReply: Bool = false
    ) async throws -> Data {
        let session = PhoneHandoffSession(server: record.server.origin, accountId: FakeSyncServer.userId, deviceId: record.deviceId)
        _ = try await PhoneHandoffSender(device: server, userId: FakeSyncServer.userId).send(
            session.offer, upload: held.plan.keys.upload, now: FakeSyncServer.now)
        let takeover = PhoneHandoffTakeover(device: server, session: session)
        let prepared = try await takeover.prepare(
            code: held.plan.keys.recoveryCode, minKeyEpoch: held.plan.manifest.keyEpoch,
            minCounter: held.plan.manifest.counter, now: FakeSyncServer.now)
        try FilePhoneManifestSlots.prepare(folder.url)
        let slots = try folder.store()
        try PhoneHandoffTakeover.startSlot(prepared, in: slots)
        let typed = Self.typed(prepared.recoveryCode, prepared.groupsToTypeBack)
        do {
            try await sayingYes { clock in
                try await takeover.finish(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock)
            }
        } catch PhoneSendFailure.mayHaveArrived where server.loseReply.withLock({ $0 }) && !reportsLostReply {
            // The server took it; this phone does not know.
        }
        return try Self.manifest(of: try #require(server.changes.withLock { $0.last }))
    }

    /// `GET /sync/v1/recovery` for the account `held` holds.
    func sealAnswer(_ held: Genesis) throws -> Data {
        let manifest = held.plan.manifest
        let fields: [String: Any] = [
            "recoveryId": held.plan.keys.recoveryId.uuidString, "keyEpoch": manifest.keyEpoch,
            "identityPublicKey": manifest.identityKey.base64EncodedString(),
            "sealed": held.plan.recovery.sealed.base64EncodedString(), "manifest": held.signed.base64EncodedString(),
            "seals": try held.plan.seals.map { try JSONSerialization.jsonObject(with: try JSONEncoder().encode($0)) },
        ]
        return try JSONSerialization.data(withJSONObject: fields)
    }

    /// As `sealAnswer`, for an account this phone does not recover.
    func anotherAccountsAnswer() async throws -> Data {
        let user = UUID()
        let plan = try PhoneMovePlan.genesis(userId: user, phoneId: UUID())
        let slots = FakeManifestSlots([user: PhoneManifestSlot(base: .newAccount)])
        let signed = Locked(Data())
        try await sayingYes { clock in
            let manifest = try PhoneManifestSigner.sign(
                plan.manifest, identityKey: plan.keys.identity, keyChange: nil, slots: slots, clock: clock)
            signed.withLock { $0 = manifest }
        }
        return try sealAnswer(Genesis(signed: signed.withLock { $0 }, plan: plan, slots: slots, store: keyStore))
    }

    private var keyStore: PhoneRootKeyStore {
        PhoneRootKeyStore(folder: folder.url, sealer: .software(folder.key))
    }

    private static func typed(_ code: String, _ numbers: [Int]) -> [Int: String] {
        let groups = code.split(separator: "-").map(String.init)
        return Dictionary(uniqueKeysWithValues: numbers.map { ($0, groups[$0 - 1]) })
    }

    // The phone's first manifest asks for the date: the owner says yes.
    private func sayingYes(_ body: (SigningClock) async throws -> Void) async throws {
        let now = FakeSyncServer.now
        do {
            try await body(SigningClock(now: now, server: now))
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = asked.answered(atMs: Int64(now.timeIntervalSince1970 * 1000))
            try await body(SigningClock(now: now, server: now, confirmation: yes))
        }
    }

    private static func manifest(of body: Data) throws -> Data {
        let fields = try JSONSerialization.jsonObject(with: body) as? [String: Any]
        return try #require(Data(base64Encoded: fields?["manifest"] as? String ?? ""))
    }
}
