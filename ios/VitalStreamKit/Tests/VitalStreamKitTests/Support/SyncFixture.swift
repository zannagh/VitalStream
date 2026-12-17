import Foundation
@testable import VitalStreamKit

/// A paired phone that holds its account's keys (`FixtureSlots`), its fake server and its in-memory stores.
struct SyncFixture {
    let server = FakeSyncServer()
    let store = InMemoryCredentialStore()
    let states = MemoryStateStore()
    let record: PairingRecord
    /// The phone's clock.
    let clock = Locked(FakeSyncServer.now)
    let phoneKeys: PhoneSyncKeySource

    init() throws {
        let deviceId = UUID()
        record = try server.state.withLock { $0.keys }.pairing(deviceId: deviceId, accountId: FakeSyncServer.userId)
        try store.save(try JSONEncoder().encode(record), in: .pairing)
        let slots = FixtureSlots(server: server, phoneId: deviceId)
        phoneKeys = PhoneSyncKeySource(folder: try Self.slotFolder()) { slots }
    }

    /// A folder with the file the account's slot would be: `PhoneSyncKeySource` finds the slot by it, `FixtureSlots` is it.
    private static func slotFolder() throws -> URL {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("VitalStreamFixtureSlot", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let file = folder.appendingPathComponent("\(FakeSyncServer.userId.uuidString.lowercased()).slot")
        if !FileManager.default.fileExists(atPath: file.path) {
            FileManager.default.createFile(atPath: file.path, contents: Data())
        }
        return folder
    }

    func engine(
        _ source: any HealthChangeSource, device: (any DeviceRequesting)? = nil, bulkAllowed: Bool = true, ownBundleId: String? = nil
    ) -> SyncEngine {
        engine(source, device: device, ownBundleId: ownBundleId, permission: { UploadPermission(recent: true, history: bulkAllowed) })
    }

    func engine(
        _ source: any HealthChangeSource, device: (any DeviceRequesting)? = nil,
        summaries: (any QuantityDayReading)? = nil, ownBundleId: String? = nil, permission: @escaping @Sendable () async -> UploadPermission
    ) -> SyncEngine {
        SyncEngine(
            store: store, device: device ?? server, source: source, states: states,
            now: { [clock] in clock.withLock { $0 } }, permission: permission, summaries: summaries, phoneKeys: phoneKeys, ownBundleId: ownBundleId, wait: { _ in })
    }

    /// Moves the phone's clock.
    func advance(by interval: TimeInterval) {
        clock.withLock { $0 = $0.addingTimeInterval(interval) }
    }

    func change(_ body: (inout FakeSyncServer.State) -> Void) {
        server.state.withLock { body(&$0) }
    }

    func stop(of body: () async throws -> Void) async -> SyncStop? {
        do {
            try await body()
            return nil
        } catch {
            return error as? SyncStop
        }
    }
}
