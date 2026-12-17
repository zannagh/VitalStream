import Foundation
import Testing
@testable import VitalStreamKit

/// Location points and device events: what is recorded, how it is anchored, and how the sync treats it.
@Suite struct ContextTests {
    private let directory = FileManager.default.temporaryDirectory.appendingPathComponent("ctx-\(UUID().uuidString)")
    private let fixture = try! SyncFixture()

    private func log(now: Date = Date()) -> FileContextEventLog {
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return FileContextEventLog(url: directory.appendingPathComponent("events.json"), now: { now })
    }

    private static let lastTime = Locked(Date.distantPast)

    /// Now, but never the same millisecond twice: the log takes two events with the same time and place for one repeat.
    static func uniqueNow() -> Date {
        lastTime.withLock { last in
            last = max(Date(), last.addingTimeInterval(0.002))
            return last
        }
    }

    static func place(_ time: Date = uniqueNow()) -> ContextEvent {
        ContextEvent(time: time, location: LocationPayload(latitude: 1.234567, longitude: 2.345678, accuracyMeters: 20.4, source: .significantChange))
    }

    static func wifi(_ event: DeviceEventPayload.Event = .wifiConnected) -> ContextEvent {
        ContextEvent(time: uniqueNow(), device: DeviceEventPayload(event: event, network: "ab12cd34ef56", networkIsName: false))
    }

    // MARK: log

    @Test func eventsGetIncreasingSequencesAndAreReadPerTypeAfterAnAnchor() {
        let log = log()
        log.record(Self.place())
        log.record(Self.wifi())
        log.record(Self.place())

        let places = log.events(of: ContextEvent.locationType, after: 0, limit: 10)
        #expect(places.map(\.sequence) == [1, 3])
        #expect(log.events(of: ContextEvent.locationType, after: 1, limit: 10).map(\.sequence) == [3])
        #expect(log.events(of: ContextEvent.wifiType, after: 0, limit: 10).count == 1)
        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 1).count == 1)
    }

    @Test func oldEventsAreDroppedAndAWipeForgetsEverything() {
        let now = Date()
        let log = log(now: now)
        log.record(Self.place(now.addingTimeInterval(-FileContextEventLog.retention - 60)))
        log.record(Self.place(now))
        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).count == 1)

        log.wipe()
        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).isEmpty)
    }

    @Test func aPointIsRoundedToAboutAMetre_AndNeverMixedWithDeviceFields() {
        let event = Self.place()
        #expect(event.location?.latitude == 1.23457)
        #expect(event.location?.accuracyMeters == 20)
        #expect(event.sample.payload.kind == .location && event.sample.payload.device == nil)
        #expect(Self.wifi(.chargingStarted).type == ContextEvent.chargingType)
        #expect(Self.wifi(.wifiDisconnected).type == ContextEvent.wifiType)
    }

    // MARK: networks

    @Test func aNetworkIsAHashUnlessTheOwnerAllowedItsName() throws {
        let secret = Data(repeating: 7, count: 32)
        let named = NetworkIdentity.make(name: "Home", fallback: nil, nameAllowed: true, secret: secret)
        let hashed = try #require(NetworkIdentity.make(name: "Home", fallback: nil, nameAllowed: false, secret: secret))
        let again = NetworkIdentity.make(name: "Home", fallback: nil, nameAllowed: false, secret: secret)
        let other = NetworkIdentity.make(name: "Home", fallback: nil, nameAllowed: false, secret: Data(repeating: 8, count: 32))

        #expect(named == NetworkIdentity(value: "Home", isName: true))
        #expect(hashed == again && hashed.isName == false && hashed.value.count == 12)
        #expect(!hashed.value.contains("Home"))
        #expect(other != hashed)
    }

    @Test func withoutTheNameTheFallbackIdentifiesTheNetwork_AndWithoutEitherThereIsNothing() {
        let secret = Data(repeating: 1, count: 32)
        let viaFallback = NetworkIdentity.make(name: nil, fallback: "gateway", nameAllowed: true, secret: secret)
        #expect(viaFallback?.isName == false)
        #expect(NetworkIdentity.make(name: nil, fallback: nil, nameAllowed: true, secret: secret) == nil)
    }

    // MARK: source

    @Test func contextTypesExistOnlyWhileTheOwnerHasThemOn() {
        let enabled = Locked(false)
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log(), isEnabled: { enabled.withLock { $0 } })
        #expect(source.types.isEmpty)
        enabled.withLock { $0 = true }
        #expect(Set(source.types) == Set(ContextEvent.types))
    }

    @Test func theRecentWindowGivesNewEventsWithTheirAnchor_HistoryGivesNothing() async throws {
        let log = log()
        log.record(Self.place())
        log.record(Self.place())
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { true })
        let type = ContextEvent.locationType

        let first = try await source.changes(of: type, in: .startingFrom(.distantPast), after: nil, limit: 10)
        let next = try await source.changes(of: type, in: .startingFrom(.distantPast), after: first.anchor, limit: 10)
        let history = try await source.changes(of: type, in: .startingBefore(Date()), after: nil, limit: 10)

        #expect(first.added.count == 2 && first.anchor == ContextChangeSource.anchor(2))
        #expect(next.isEmpty)
        #expect(history.isEmpty)
    }

    // MARK: sync

    @Test func eventsAreSealedUnderTheirGroupAndSentWithTheSync() async throws {
        fixture.change { $0.keys.groups["location"] = .init(); $0.keys.groups["device"] = .init() }
        let log = log()
        log.record(Self.place())
        log.record(Self.wifi())
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { true })

        let report = try await fixture.engine(source).run()
        // Every event seals to the same size, and the server's times are minutes.
        let sizes = Set(fixture.server.batches.flatMap(\.samples).map(\.ciphertext.count))
        #expect(sizes.count == 1)
        #expect(fixture.server.batches.flatMap(\.samples).allSatisfy { $0.startUs % 60_000_000 == 0 })

        #expect(report.uploaded == 2)
        #expect(Set(fixture.server.batches.map(\.group)) == ["location", "device"])
        // Sent once: the next sync has nothing new.
        #expect(try await fixture.engine(source).run().uploaded == 0)
    }

    @Test func aGroupWithoutAKeyIsSkipped() async throws {
        let log = log()
        log.record(Self.place())
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { true })

        #expect(try await fixture.engine(source).run().uploaded == 0)
        #expect(fixture.server.batches.isEmpty)
    }

    @Test func whenTheAccountHasContextOffOnlyContextWaits_AndItTriesAgainLater() async throws {
        fixture.change { $0.keys.groups["location"] = .init() }
        let log = log()
        log.record(Self.place())
        let health = FakeHealthSource.sample()
        let base = FakeHealthSource(["HKQuantityTypeIdentifierHeartRate": [([health], [])]])
        let source = ContextChangeSource(base: base, log: log, isEnabled: { true })
        let refusing = ContextRefusing(server: fixture.server, refuse: true)

        let report = try await fixture.engine(source, device: refusing).run()

        #expect(report.uploaded == 1)
        #expect(fixture.server.batches.map(\.group) == ["vitals"])
        #expect(fixture.states.state.withLock { $0?.contextPausedUntil } != nil)
        let posts = fixture.server.posts.count

        // Within the pause the server is not asked again.
        _ = try await fixture.engine(source, device: ContextRefusing(server: fixture.server, refuse: false)).run()
        #expect(fixture.server.posts.count == posts)

        // After it, and once the owner turned it on, the point goes.
        fixture.advance(by: SyncState.contextPause + 1)
        let report2 = try await fixture.engine(source, device: ContextRefusing(server: fixture.server, refuse: false)).run()
        #expect(report2.uploaded == 1)
        #expect(fixture.server.batches.map(\.group).contains("location"))
    }

    @Test func overMobileDataOffNothingOfItIsSentEither() async throws {
        fixture.change { $0.keys.groups["location"] = .init() }
        let log = log()
        log.record(Self.place())
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { true })
        let off: @Sendable () async -> UploadPermission = { UploadPermission(recent: false, history: false) }

        let stop = await fixture.stop { _ = try await fixture.engine(source, permission: off).run() }

        #expect(stop == .mobileDataOff)
        #expect(fixture.server.batches.isEmpty)
    }

    @Test func numbersAreNeverReused_AfterAWipeOrADrop() {
        let log = log()
        log.record(Self.place())
        log.record(Self.place())
        log.wipe()
        log.record(Self.place())
        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).map(\.sequence) == [3])

        log.drop(type: ContextEvent.locationType, upTo: 3)
        log.record(Self.place())
        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).map(\.sequence) == [4])
    }

    @Test func anUnreadableFileNeverSendsTheNumbersBackToZero() throws {
        let log = log()
        log.record(Self.place())
        log.record(Self.place())
        // At the next launch the file cannot be read and the journal is gone: the numbers still go on.
        try Data("not json".utf8).write(to: directory.appendingPathComponent("events.json"))
        try? FileManager.default.removeItem(at: directory.appendingPathComponent("events.journal"))
        let again = self.log()

        again.record(Self.place())

        #expect(again.events(of: ContextEvent.locationType, after: 0, limit: 10).map(\.sequence) == [3])
    }

    @Test func nothingOlderThanTheRetentionIsSent_EvenIfItIsStillInTheFile() {
        var now = Date()
        let clock = Locked(now)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let log = FileContextEventLog(url: directory.appendingPathComponent("events.json"), now: { clock.withLock { $0 } })
        log.record(Self.place(now))
        now = now.addingTimeInterval(FileContextEventLog.retention + 60)
        clock.withLock { $0 = now }

        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).isEmpty)
    }

    @Test func samplesReadBeforeTheSourceRefusedThemAreDroppedNotSent() async throws {
        let sample = FakeHealthSource.sample()
        let base = FakeHealthSource(["HKQuantityTypeIdentifierHeartRate": [([sample], [])]])
        let refusing = RefusingSource(base: base)

        let report = try await fixture.engine(refusing).run()

        #expect(fixture.server.batches.isEmpty)
        #expect(report.uploaded == 0)
        // The page counted as read: the anchor moved on, so it is not sent later either.
        #expect(fixture.states.state.withLock { $0?.historyAnchors["HKQuantityTypeIdentifierHeartRate"] } != nil)
    }

    @Test func theToggleIsAskedBeforeEveryBatch() async throws {
        // Two pages' worth in one read: more than one batch, with the toggle going off after the first upload.
        let samples = (0..<(SyncEngine.pageSize + 1)).map { _ in FakeHealthSource.sample() }
        let base = FakeHealthSource(["HKQuantityTypeIdentifierHeartRate": [(samples, [])]])
        let server = fixture.server
        let source = RefusingSource(base: base, allows: { server.batches.isEmpty })

        let report = try await fixture.engine(source).run()

        #expect(fixture.server.batches.count == 1)
        #expect(report.uploaded == fixture.server.batches[0].samples.count)
        #expect(report.uploaded < samples.count)
    }

    @Test func theSendWindowIsShorterThanTheShortestTombstone() {
        let serverTombstoneDays = 30.0
        let serverUndoDays = 7.0
        #expect(FileContextEventLog.retention < (serverTombstoneDays - serverUndoDays) * 24 * 3600)
    }

    @Test func eventsTheServerAcknowledgedAreDroppedFromTheLog() async throws {
        let log = log()
        log.record(Self.place())
        log.record(Self.place())
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { true })

        _ = try await source.changes(of: ContextEvent.locationType, in: .startingFrom(.distantPast), after: ContextChangeSource.anchor(1), limit: 10)

        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).map(\.sequence) == [2])
    }

    @Test func theEnvelopeHoldsTheMinuteAndTheSealedRecordTheExactTime() {
        let time = Date(timeIntervalSince1970: 1_700_000_123.456)
        let sample = ContextEvent(time: time, location: LocationPayload(latitude: 1, longitude: 2, accuracyMeters: 5, source: .visitArrival)).sample
        #expect(sample.startMicros == 1_700_000_100_000_000)
        #expect(sample.payload.location?.timeMicros == 1_700_000_123_456_000)
    }

    @Test func theManifestIsTheSwitchForTheAccount() async throws {
        let seen = Locked<[Bool]>([])
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: FakeHealthSource([:]), states: fixture.states,
            now: { FakeSyncServer.now },
            onContextAllowed: { report in report.apply { seen.withLock { $0.append(report.allowed) } } }, phoneKeys: fixture.phoneKeys, wait: { _ in })
        _ = try await engine.run()
        fixture.change { $0.keys.groups["location"] = .init(); $0.keys.groups["device"] = .init(); $0.counter += 1 }
        _ = try await engine.run()
        #expect(seen.withLock { $0 } == [false, true])
    }

    @Test func theTypeGroupMapKnowsTheContextTypes() {
        #expect(VS1TypeGroups.group(of: ContextEvent.locationType) == "location")
        #expect(VS1TypeGroups.group(of: ContextEvent.wifiType) == "device")
        #expect(VS1TypeGroups.group(of: ContextEvent.chargingType) == "device")
        #expect(WriteTier.of(ContextEvent.locationType) == .blocked)
        #expect(HealthTypeCatalog.unsupported().allSatisfy { !ContextEvent.isContextType($0) })
    }
}

/// Answers 423 to a batch of the location group while `refuse` is on, as a server with context data off does.
private struct ContextRefusing: DeviceRequesting {
    let server: FakeSyncServer
    let refuse: Bool

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if refuse, method == "POST", path.hasSuffix("batches"), let body,
           let batch = try? JSONDecoder().decode(UploadBatch.self, from: body), batch.group == "location" {
            throw APIError.status(423)
        }
        return try await server.send(path, method: method, body: body)
    }
}

/// A source that reads normally but no longer allows anything to be sent.
private struct RefusingSource: HealthChangeSource {
    let base: FakeHealthSource
    var allows: @Sendable () -> Bool = { false }

    var types: [String] { base.types }

    func changes(of type: String, in window: SampleWindow, after anchor: Data?, limit: Int) async throws -> HealthChanges {
        try await base.changes(of: type, in: window, after: anchor, limit: limit)
    }

    func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        .gone
    }

    func mayUpload(type: String) -> Bool {
        allows()
    }
}
