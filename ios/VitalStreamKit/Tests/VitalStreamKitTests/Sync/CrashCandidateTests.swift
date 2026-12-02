import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// Things that could trap or make HealthKit raise.
struct CrashCandidateTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"

    /// The file build 2 wrote: one `anchors` list, and none of the later fields.
    @Test(arguments: [true, false])
    func build2StateFilesDecode(completed: Bool) throws {
        let url = URL.temporaryDirectory.appending(path: "vs-build2-\(UUID().uuidString).json")
        defer { try? FileManager.default.removeItem(at: url) }
        let last = completed ? #","lastCompleted":700000000"# : ""
        try Data("""
            {"deviceId":"00000000-0000-4000-8000-000000000001","sourceSalt":"AAEC",\
            "anchors":{"\(Self.heart)":"AQID"}\(last)}
            """.utf8).write(to: url)

        var state = try #require(try FileSyncStateStore(url: url).load())
        #expect(state.needsRescan && state.knownTypes == nil && state.deferredSeries.isEmpty)
        #expect(state.sourceSalt == Data([0, 1, 2]) && (state.lastCompleted != nil) == completed)
        state.startScan(now: FakeSyncServer.now)
        state.noteTypes([Self.heart])
        #expect(!state.needsRescan && state.recentAnchors.isEmpty && state.knownTypes == [Self.heart])
    }

    @Test func aBuild2StateSyncs() async throws {
        let fixture = try SyncFixture()
        let json = """
            {"deviceId":"\(fixture.record.deviceId.uuidString)","sourceSalt":"AAEC","anchors":{},"lastCompleted":700000000}
            """
        try fixture.states.save(try JSONDecoder().decode(SyncState.self, from: Data(json.utf8)))
        _ = try await fixture.engine(FakeHealthSource([:])).run()
        #expect(try fixture.states.load()?.scan == SyncState.currentScan)
    }

    @Test(arguments: [Double.nan, .infinity, -.infinity, 1e30, -1e30])
    func extremeDatesDoNotTrap(seconds: Double) {
        _ = HealthSample.micros(Date(timeIntervalSince1970: seconds))
    }

    @Test func typesThisSystemDoesNotKnowAreListed() {
        let unknown = "HKQuantityTypeIdentifierNotInThisSystem"
        #expect(HealthTypeCatalog.unsupported(in: [Self.heart, unknown]) == [unknown])
        #expect(HealthTypeCatalog.unsupported(in: VS1TypeGroups.types).isEmpty)
    }

    /// HealthKit raises for a quantity in a unit its type does not take.
    @Test func everyWritableUnitFitsItsType() throws {
        for (name, entry) in WritableTypes.all {
            if let unit = entry.unit, let type = HealthTypeCatalog.sampleType(named: name) as? HKQuantityType {
                #expect(HealthUnits.unit(unit, for: type) != nil, Comment(rawValue: name))
            }
        }
        let steps = try #require(HKObjectType.quantityType(forIdentifier: .stepCount))
        #expect(HealthUnits.unit("kg", for: steps) == nil)
    }

    @Test func theEffortUnitIsLeftOutWhereTheSystemDoesNotKnowIt() {
        #expect(!HealthUnits.symbols(knowsEffort: false).contains("appleEffortScore"))
        #expect(HealthUnits.symbols(knowsEffort: true).contains("appleEffortScore"))
    }
}
