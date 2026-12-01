import Foundation
import Testing
@testable import VitalStreamKit

struct SyncStateFileTests {
    @Test func anchorsSurviveARestartAndADamagedFileStartsOver() throws {
        let folder = URL.temporaryDirectory.appending(path: "vs-test-\(UUID().uuidString)")
        let url = folder.appending(path: "state.json")
        defer {
            try? FileManager.default.removeItem(at: url)
            try? FileManager.default.removeItem(at: folder)
        }
        let store = FileSyncStateStore(url: url)
        #expect(try store.load() == nil)
        var state = SyncState(deviceId: UUID(), now: Date(timeIntervalSince1970: 1_800_000_000))
        state.historyAnchors["HKQuantityTypeIdentifierStepCount"] = Data([1, 2, 3])
        state.recentAnchors["HKQuantityTypeIdentifierStepCount"] = Data([4])
        state.pausedUntil = Date(timeIntervalSince1970: 1_800_000_100)
        try store.save(state)
        #expect(try FileSyncStateStore(url: url).load() == state)
        try Data("not json".utf8).write(to: url)
        #expect(try store.load() == nil)
        try store.delete()
        #expect(!FileManager.default.fileExists(atPath: url.path()))
        try store.delete()
    }

    /// The expected value was computed outside Swift, from the server's description of the hash.
    @Test func theContentHashMatchesAnIndependentEncoding() throws {
        let id = UUID(uuidString: "00000000-0000-4000-8000-000000000001")!
        let key = UploadDataKey(
            hpkeEnc: Data(repeating: 1, count: 32), wrappedDek: Data(repeating: 2, count: 48),
            commitTag: Data(repeating: 3, count: 32))
        let sample = UploadSample(
            uuid: id, type: "HKQuantityTypeIdentifierHeartRate", startUs: 5, endUs: 6, sourceId: id,
            payloadVersion: 1, nonce: Data(repeating: 4, count: 12), ciphertext: Data(repeating: 5, count: 80))
        let hash = try UploadBatch.hash(
            batchId: id, keyEpoch: 1, context: DataKeyContext(userId: id, group: "vitals", groupEpoch: 2),
            dataKey: key, samples: [sample])
        #expect(hash.map { String(format: "%02x", $0) }.joined() == "a7a5800b20b103d1b6aeb0ee9ccfca233dbdabcd3327922d77a55ffed709ca4d")
    }
}
