import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's side of the history re-sync: the retirement message is the published one (version 3); a phone-keyed
/// sync re-scans once per key epoch and only then counts as sent again; the retirement signs exactly what the owner was
/// shown and a 409 means it changed.
struct PhoneHistoryTests {
    @Test func theRetirementMessageIsThePublishedOne_AndOnlyItsSignatureVerifies() throws {
        let vector = try VectorFile.load("vs1/history-retire.json")
        let entry = try #require(try vector["accepted"].array.first)
        let user = try entry["user_id"].uuid
        let message = try HistoryRetireSignature.message(userId: user, terms: try terms(entry))
        let expected = try entry["message"].hex
        #expect(message == expected)
        let key = try Curve25519.Signing.PublicKey(rawRepresentation: try entry["upload_public_key"].hex)
        let published = try entry["signature"].hex
        #expect(key.isValidSignature(published, for: message))
        for refused in try vector["refused"].array {
            let other = try HistoryRetireSignature.message(userId: try refused["user_id"].uuid, terms: try terms(refused))
            let signature = try refused["signature"].hex
            let name = try refused["name"].string
            #expect(!key.isValidSignature(signature, for: other), "\(name)")
        }
    }

    @Test func aPhoneKeyedSyncReScansOncePerKeyEpoch_FromTheServersCount() throws {
        let now = Date(timeIntervalSince1970: 1_800_000_000)
        var state = SyncState(deviceId: UUID(), now: now)
        state.lastCompleted = now
        state.historyAnchors = ["HKQuantityTypeIdentifierStepCount": Data([1])]
        state.startHistoryResync(keyEpoch: 4, now: now, baseline: ["activity": 5])
        #expect(state.historyAnchors.isEmpty)
        #expect(state.resync["activity"] == GroupResync(baseline: 5))
        state.historyAnchors = ["HKQuantityTypeIdentifierStepCount": Data([2])]
        state.resync["activity"]?.resealed = 2
        state.startHistoryResync(keyEpoch: 4, now: now, baseline: ["activity": 9])
        #expect(!state.historyAnchors.isEmpty)
        #expect(state.resync["activity"]?.expectedOlder == 3)
        let older = try JSONDecoder().decode(SyncState.self, from: try JSONEncoder().encode(SyncState(deviceId: UUID(), now: now)))
        #expect(older.historyResyncEpoch == nil && older.resync.isEmpty)
    }

    @Test func nothingIsOfferedBeforeTheGroupIsReadUnderThisEpoch_OrWhenNothingIsLeft() {
        var resync = GroupResync(baseline: 3)
        resync.read = ["HKQuantityTypeIdentifierStepCount": 4]
        resync.oldestRead = ["HKQuantityTypeIdentifierStepCount": 1]
        let group = PhoneHistoryStatus.Group(group: "activity", groupEpoch: 2, olderSamples: 3, highWaterSeq: 9, olderTypes: [.init(type: "HKQuantityTypeIdentifierStepCount", oldestStartUs: 1)])
        let reading = HistoryResyncProgress(keyEpoch: 4, groups: ["activity": resync], deferredTypes: [:])
        #expect(HistoryOffer.decide(group, keyEpoch: 4, progress: nil) == .stillReading)
        #expect(HistoryOffer.decide(group, keyEpoch: 4, progress: reading) == .stillReading)
        resync.historyRead = true
        let read = HistoryResyncProgress(keyEpoch: 4, groups: ["activity": resync], deferredTypes: [:])
        #expect(HistoryOffer.decide(group, keyEpoch: 5, progress: read) == .stillReading)
        #expect(HistoryOffer.decide(group, keyEpoch: 4, progress: read) == .offer)
        let none = PhoneHistoryStatus.Group(group: "activity", groupEpoch: 2, olderSamples: 0, highWaterSeq: 9, olderTypes: [])
        #expect(HistoryOffer.decide(none, keyEpoch: 4, progress: read) == .nothingLeft)
    }

    @Test func theRetirementSignsWhatWasShown_AndAConflictMeansItChanged() async throws {
        let upload = Curve25519.Signing.PrivateKey()
        let user = UUID()
        let group = PhoneHistoryStatus.Group(group: "activity", groupEpoch: 2, olderSamples: 3, highWaterSeq: 9, olderTypes: [])
        let device = RetireDevice(status: 200)
        let retired = try await PhoneHistoryControl(device: device).retire(group, keyEpoch: 4, userId: user, uploadKey: upload, now: Date(timeIntervalSince1970: 1_800_000_000))
        #expect(retired == 3)
        let sent = try #require(device.sent.withLock { $0 })
        let body = try JSONSerialization.jsonObject(with: sent) as? [String: Any]
        let terms = HistoryRetirementTerms(
            retirementId: try #require(UUID(uuidString: body?["retirementId"] as? String ?? "")), group: "activity", groupEpoch: 2, keyEpoch: 4,
            count: 3, highWaterSeq: 9, atMs: 1_800_000_000_000)
        let signature = try #require(Data(base64Encoded: body?["signature"] as? String ?? ""))
        #expect(upload.publicKey.isValidSignature(signature, for: try HistoryRetireSignature.message(userId: user, terms: terms)))
        await #expect(throws: PhoneHistoryError.changed) {
            try await PhoneHistoryControl(device: RetireDevice(status: 409)).retire(group, keyEpoch: 4, userId: user, uploadKey: upload, now: Date())
        }
    }

    private func terms(_ entry: JSON) throws -> HistoryRetirementTerms {
        HistoryRetirementTerms(
            retirementId: try entry["retirement_id"].uuid, group: try entry["group"].string, groupEpoch: try entry["group_epoch"].int64,
            keyEpoch: try entry["key_epoch"].int64, count: try entry["count"].int64, highWaterSeq: try entry["high_water_seq"].int64,
            atMs: try entry["at_ms"].int64)
    }
}

private final class RetireDevice: DeviceRequesting, @unchecked Sendable {
    let status: Int
    let sent = Locked<Data?>(nil)

    init(status: Int) {
        self.status = status
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        #expect(path == "sync/v1/history/retire" && method == "POST")
        sent.withLock { $0 = body }
        guard status == 200 else {
            throw APIError.status(status)
        }
        return Data(#"{"retired":3}"#.utf8)
    }

    func send(_ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void) async throws -> Data {
        try await atItsTurn()
        return try await send(path, method: method, body: body)
    }
}
