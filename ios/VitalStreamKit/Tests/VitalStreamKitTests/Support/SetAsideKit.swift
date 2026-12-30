import Foundation
import Testing
@testable import VitalStreamKit

/// A phone whose recovery was sent and never answered, with a rotated secret the server acknowledged: what setting aside
/// and continuing must keep whole, whatever happens on the way.
@MainActor
struct SetAsideKit {
    let phone = RecoveredPhoneKit()
    /// Called before every change to a file or a credential.
    let onChange = Locked<@Sendable () throws -> Void>({})

    var folder: URL { phone.folder.url }
    var credentials: InMemoryCredentialStore { phone.credentials }

    @discardableResult
    func sentRecovery() async throws -> PairingRecord {
        let held = try await phone.lostPhone()
        let record = try phone.enrolled()
        let server = FakeRecoveryServer(answer: try phone.sealAnswer(held))
        _ = try await phone.requestRecovery(held, server: server, record: record)
        let pending = DeviceSecret.random()
        try credentials.save(pending.bytes, in: .pendingSecret)
        try credentials.save(pending.hash, in: .pendingAcknowledged)
        return record
    }

    /// This app becomes the recovery device of `account` again, as another device.
    func pairAnotherDevice(_ account: UUID) throws -> PairingRecord {
        let record = PairingRecord(
            server: ServerAddress("https://vitalstream.test")!, deviceId: UUID(), identityKeyFingerprint: Data(),
            queueSigningKeyFingerprint: Data([7]), pairedAt: FakeSyncServer.now, accountId: account, awaitsRecovery: true)
        credentials.replace([
            .deviceKey: DeviceSecret.random().bytes, .deviceSecret: DeviceSecret.random().bytes,
            .pairing: try JSONEncoder().encode(record),
        ])
        return record
    }

    func parking(_ store: PairingStore) throws -> RecoveryParking {
        let onChange = onChange
        return RecoveryParking(
            slots: try phone.folder.store(), credentials: credentials, session: store.deviceSession,
            willChange: { try onChange.withLock { $0 }() })
    }

    /// The app is opened: the repair runs, then the pairing is read.
    func launched() -> PairingStore {
        let store = phone.unloaded()
        store.load(folder: folder) { try parking(store) }
        return store
    }

    func setAside(_ store: PairingStore) async -> Bool {
        await store.setRecoveryAside(folder: folder) { try parking(store) }
    }

    /// True when the app asks about other keys instead.
    @discardableResult
    func resume(_ id: UUID, _ store: PairingStore, keepingOtherKeys: Bool = false) async -> Bool {
        await store.continueRecovery(id, keepingOtherKeys: keepingOtherKeys, folder: folder) { try parking(store) }
    }

    func delete(_ id: UUID, _ store: PairingStore) async {
        await store.deleteSetAside(id, folder: folder) { try parking(store) }
    }

    func list(_ store: PairingStore) {
        store.listSetAside(folder: folder) { try parking(store) }
    }

    func state() throws -> KeptState {
        try KeptState.read(folder, credentials)
    }

    func restore(_ state: KeptState) throws {
        try state.restore(folder, credentials)
    }

    /// Every state the phone passes through during `body`, the last one included.
    func states(during body: () async -> Void) async throws -> [KeptState] {
        let seen = Locked([KeptState]())
        let (folder, credentials) = (folder, credentials)
        let look: @Sendable () throws -> Void = {
            let state = try KeptState.read(folder, credentials)
            seen.withLock { $0.append(state) }
        }
        onChange.withLock { $0 = look }
        credentials.onChange.withLock { $0 = { try? look() } }
        await body()
        onChange.withLock { $0 = {} }
        credentials.onChange.withLock { $0 = {} }
        return seen.withLock { $0 } + [try state()]
    }

    /// Fails the change number `index` and all after it, as a full disk does. False once there is no such change.
    func fail(from index: Int, during body: () async -> Void) async -> Bool {
        let count = Locked(0)
        onChange.withLock {
            $0 = {
                let isFull = count.withLock { count in
                    count += 1
                    return count > index
                }
                if isFull {
                    throw POSIXError(.ENOSPC)
                }
            }
        }
        await body()
        onChange.withLock { $0 = {} }
        return count.withLock { $0 } > index
    }

    /// The files of the account that are in use, without archived and parked ones.
    func activeFiles(_ state: KeptState) -> [String: Data] {
        state.files.filter { $0.key.hasSuffix(".slot") || $0.key.hasSuffix(".keys") }
    }
}
