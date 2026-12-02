import Foundation
import Testing
@testable import VitalStreamKit

@Suite struct MobileDataTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private let fixture = try! SyncFixture()

    private func situation(_ path: NetworkSituation.Path, charging: Bool = false) -> NetworkSituation {
        NetworkSituation(path: path, isCharging: charging)
    }

    // MARK: policy

    @Test func unmeteredAndOfflineAllowEverythingWhateverTheSetting() {
        for setting in MobileDataSetting.allCases {
            for path in [NetworkSituation.Path.unmetered, .offline] {
                #expect(UploadPermission.evaluate(setting: setting, situation: situation(path)) == .everything)
            }
        }
    }

    @Test func offHoldsEverythingBackOnAMeteredNetwork_EvenWhileCharging() {
        for path in [NetworkSituation.Path.expensive, .lowData, .unknown] {
            let permission = UploadPermission.evaluate(setting: .off, situation: situation(path, charging: true))
            #expect(permission == UploadPermission(recent: false, history: false))
        }
    }

    @Test func recentOnlyLetsRecentDataGoAndHistoryWaitsForWiFiOrCharging() {
        for path in [NetworkSituation.Path.expensive, .lowData, .unknown] {
            #expect(UploadPermission.evaluate(setting: .recentOnly, situation: situation(path))
                == UploadPermission(recent: true, history: false))
            #expect(UploadPermission.evaluate(setting: .recentOnly, situation: situation(path, charging: true)) == .everything)
        }
    }

    @Test func everythingGoesOnAMeteredNetwork() {
        #expect(UploadPermission.evaluate(setting: .everything, situation: situation(.expensive)) == .everything)
    }

    @Test func theDefaultIsRecentOnly() {
        #expect(MobileDataSetting.standard == .recentOnly)
    }

    @Test func theWaitReasonNamesTheCause() {
        let cellular = situation(.expensive)
        #expect(UploadPermission(recent: false, history: false).waitReason(situation: cellular)?.contains("off") == true)
        #expect(UploadPermission(recent: true, history: false).waitReason(situation: cellular)?.contains("History") == true)
        #expect(UploadPermission.everything.waitReason(situation: cellular) == nil)
    }

    // MARK: engine

    @Test func withMobileDataOffNothingIsReadOrSentAndNoRequestIsMade() async throws {
        let source = FakeHealthSource([Self.heart: [([FakeHealthSource.sample()], [])]])
        let off: @Sendable () async -> UploadPermission = { UploadPermission(recent: false, history: false) }

        let stop = await fixture.stop { _ = try await fixture.engine(source, permission: off).run() }

        #expect(stop == .mobileDataOff)
        #expect(stop?.isWaiting == true)
        #expect(fixture.server.batches.isEmpty)
        #expect(fixture.server.posts.isEmpty)
    }

    @Test func recentOnlySendsTheRecentWindowAndHoldsAFirstSyncsHistory() async throws {
        let recent = FakeHealthSource.sample()
        let history = FakeHealthSource.sample()
        let source = FakeHealthSource([Self.heart: [([history], [])]], recent: [Self.heart: [([recent], [])]])
        let recentOnly: @Sendable () async -> UploadPermission = { UploadPermission(recent: true, history: false) }

        let stop = await fixture.stop { _ = try await fixture.engine(source, permission: recentOnly).run() }

        #expect(stop == .waitingForWiFiOrPower)
        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) } == [recent.uuid])

        _ = try await fixture.engine(source).run()
        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) } == [recent.uuid, history.uuid])
    }

    @Test func recentOnlyCompletesWhenThereIsNoHistoryToSend() async throws {
        let recent = FakeHealthSource.sample()
        let source = FakeHealthSource([:], recent: [Self.heart: [([recent], [])]])
        let recentOnly: @Sendable () async -> UploadPermission = { UploadPermission(recent: true, history: false) }

        let report = try await fixture.engine(source, permission: recentOnly).run()

        #expect(report.uploaded == 1)
    }
}
