import Foundation
import Testing
@testable import VitalStreamKit

/// The engine on the phone, with fake providers: what runs, what is recorded, and that off stops and erases everything.
@MainActor
@Suite struct LocationRulesDriverTests {
    @Test func batterySaverAsksNoProviderForAnything() async {
        let harness = DriverHarness()
        harness.walking(for: 600)

        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        await harness.driver.tick()
        await harness.driver.power(PowerState(batteryLevel: 0.9))

        #expect(harness.fakes.motionReads == 0)
        #expect(harness.fakes.started.isEmpty && harness.fakes.regions.isEmpty && harness.fakes.ticks.isEmpty)
        #expect(harness.store.saves == 0)
    }

    @Test func aWalkStartsLiveUpdatesAndRecordsSpacedTrackPoints() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)

        await harness.driver.wake(.visitDeparture, fix: RulesHarness.point(0, 0))
        #expect(harness.fakes.started == [.hundredMeters])
        await harness.driver.liveFix(RulesHarness.point(10, 0, accuracy: 20, speed: 1.4))
        harness.now = harness.now.addingTimeInterval(30)
        await harness.driver.liveFix(RulesHarness.point(50, 0, accuracy: 20, speed: 1.4))
        harness.now = harness.now.addingTimeInterval(31)
        await harness.driver.liveFix(RulesHarness.point(90, 0, accuracy: 20, speed: 1.44))

        let tracks = harness.tracks
        #expect(tracks.count == 2)
        #expect(tracks.map { $0.location?.activityKind } == [.walking, .walking])
        #expect(tracks.last?.location?.speed == 1.4)
        #expect(harness.store.stored?.session != nil)
    }

    @Test func aRegionExitIsRecordedAndTheRegionIsSetAgain() async {
        let harness = DriverHarness()
        harness.preset = .detailed

        await harness.driver.wake(.regionExit, fix: RulesHarness.point(200, 0, accuracy: 30))

        let exits = harness.log.events(of: ContextEvent.locationType, after: 0, limit: 10)
        #expect(exits.map { $0.location?.source } == [.regionExit])
        #expect(harness.fakes.regions == [DepartureRegion(around: RulesHarness.point(200, 0, accuracy: 30))])
        #expect(harness.fakes.started.isEmpty)
    }

    @Test func aTickReadsTheMotionAgain_SoASteadyWalkKeepsGoing() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        harness.now = harness.now.addingTimeInterval(400)
        await harness.driver.tick()

        #expect(harness.fakes.motionReads == 2)
        #expect(harness.fakes.stops == 0)
        #expect(harness.driver.state.session != nil)
    }

    @Test func lowPowerModeStopsTheLiveUpdates() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        await harness.driver.power(PowerState(isLowPowerMode: true))

        #expect(harness.fakes.stops == 1)
        #expect(harness.driver.state.session == nil)
    }

    @Test func stopClearsRegionsEvenWhenThisRunSetNone_AndEndsTheSession() async {
        let harness = DriverHarness()
        await harness.driver.stop()
        #expect(harness.fakes.clears == 1)

        harness.preset = .balanced
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        await harness.driver.stop()

        #expect(harness.fakes.clears == 2)
        #expect(harness.fakes.stops == 2)
        #expect(harness.fakes.ticks.last == .some(nil))
    }

    @Test(arguments: [true, false])
    func offOnThePhoneOrTheServer_StopsAllAndErasesTheLogAndState(serverOff: Bool) async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        await harness.driver.liveFix(RulesHarness.point(5, 0, speed: 1))
        #expect(!harness.tracks.isEmpty)

        if serverOff {
            harness.recording = false
        }
        await harness.driver.turnOff()

        #expect(harness.tracks.isEmpty)
        #expect(harness.store.stored == nil)
        #expect(harness.fakes.stops == 1 && harness.fakes.clears == 1)
        await harness.driver.liveFix(RulesHarness.point(9, 0, speed: 1))
        #expect(harness.tracks.isEmpty)
    }

    @Test func forgetting_StopsAllAndErasesTheState_ButLeavesTheLogToItsOwner() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        await harness.driver.liveFix(RulesHarness.point(5, 0, speed: 1))

        await harness.driver.forget()

        #expect(harness.store.stored == nil && harness.driver.state == LocationRulesState())
        #expect(harness.fakes.stops == 1 && harness.fakes.clears == 1)
        #expect(harness.tracks.count == 1)
    }

    @Test(arguments: [false, true])
    func recordingTurnedOffWhileMotionIsRead_StartsNothing_AndStopsWhatRuns(running: Bool) async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)
        if running {
            await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        }
        let (saves, started) = (harness.store.saves, harness.fakes.started.count)
        harness.fakes.suspends = true

        let waking = Task { await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0)) }
        while harness.fakes.pending == nil {
            await Task.yield()
        }
        harness.recording = false
        harness.fakes.pending?.resume()
        await waking.value

        #expect(harness.store.saves == saves && harness.fakes.started.count == started)
        #expect(harness.fakes.stops == (running ? 1 : 0))
        #expect(harness.fakes.regions.isEmpty)
    }

    @Test func aRegionLeftFromAnEarlierChoice_IsClearedOnTheNextWake_UnderBatterySaver() async {
        let harness = DriverHarness()
        harness.fakes.mayHaveRegion = true

        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        #expect(harness.fakes.clears == 1)
        #expect(harness.fakes.motionReads == 0)
    }

    @Test func aRegionClearThatNeverReturns_StillLeavesNoStateAndNoLog() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        await harness.driver.liveFix(RulesHarness.point(5, 0, speed: 1))
        harness.fakes.clearHangs = true

        let off = Task { await harness.driver.turnOff() }
        while harness.fakes.hung == nil {
            await Task.yield()
        }

        #expect(harness.store.stored == nil && harness.driver.state == LocationRulesState())
        #expect(harness.tracks.isEmpty)
        #expect(harness.fakes.stops == 1)
        harness.fakes.hung?.resume()
        await off.value
    }

    @Test func whileRecordingIsOff_NothingRunsOrIsRecorded() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.recording = false
        harness.walking(for: 600)

        await harness.driver.wake(.regionExit, fix: RulesHarness.point(0, 0))

        #expect(harness.fakes.motionReads == 0 && harness.fakes.started.isEmpty)
        #expect(harness.log.events(of: ContextEvent.locationType, after: 0, limit: 10).isEmpty)
    }

    @Test func theStateCarriesOverALaunch_AndASessionStartsAgain() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        harness.now = harness.now.addingTimeInterval(60)

        let relaunched = harness.make()
        await relaunched.resume()

        #expect(relaunched.state.usage.seconds == harness.driver.state.usage.seconds + 60)
        #expect(harness.fakes.started == [.hundredMeters, .hundredMeters])
    }

    @Test func choosingBatterySaverStopsEverything() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        harness.preset = .batterySaver
        await harness.driver.settingsChanged()

        #expect(harness.fakes.stops == 1 && harness.fakes.clears == 1)
    }

    @Test func aNewTimeZoneMovesTheDay() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        var tokyo = Calendar(identifier: .gregorian)
        tokyo.timeZone = TimeZone(identifier: "Asia/Tokyo")!

        await harness.driver.setCalendar(tokyo)

        #expect(harness.driver.calendar.timeZone == tokyo.timeZone)
    }
}
