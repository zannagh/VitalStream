import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's progress view reads each group's stage from the re-sync's own record (S4).
struct GroupResyncStageTests {
    @Test func aGroupMovesFromReading_ThroughWaiting_ToReadInFull() {
        var resync = GroupResync(baseline: 5)
        resync.read = ["HKQuantityTypeIdentifierStepCount": 3, "HKQuantityTypeIdentifierDistanceWalkingRunning": 2]
        resync.resealed = 4
        let reading = HistoryResyncProgress(keyEpoch: 2, groups: ["activity": resync], deferredTypes: [:])
        #expect(reading.stage(of: "activity") == .reading(read: 5, resealed: 4, baseline: 5))

        resync.historyRead = true
        let waiting = HistoryResyncProgress(keyEpoch: 2, groups: ["activity": resync], deferredTypes: ["activity": ["HKQuantityTypeIdentifierStepCount"]])
        #expect(waiting.stage(of: "activity") == .waiting(types: ["HKQuantityTypeIdentifierStepCount"], resealed: 4, baseline: 5))

        let done = HistoryResyncProgress(keyEpoch: 2, groups: ["activity": resync, "vitals": GroupResync(baseline: 0)], deferredTypes: [:])
        #expect(done.stage(of: "activity") == .readInFull(read: 5, resealed: 4, baseline: 5))
        #expect(done.stages.map(\.group) == ["activity", "vitals"])
        #expect(done.stage(of: "sleep") == .reading(read: 0, resealed: 0, baseline: 0))
    }
}
