import Foundation
import Testing
@testable import VitalStreamKit

/// The diagnostics screen compares what Health holds with how far the sync got. All values are made up.
@MainActor
struct SyncDiagnosticsTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"
    private static let sleep = "HKCategoryTypeIdentifierSleepAnalysis"

    @Test func anchorProgressFollowsTheStateAndThisRun() {
        var state = SyncState(deviceId: UUID(), now: Date())
        state.historyAnchors[Self.steps] = Data([1])
        state.historyAnchors[Self.heart] = Data([1])
        var caughtUp = TypeProgress()
        (caughtUp.recentCaughtUp, caughtUp.historyCaughtUp, caughtUp.acknowledged) = (true, true, 12)
        var failed = TypeProgress()
        failed.lastError = SyncStop.offline.explanation

        let steps = TypeDiagnostics.make(type: Self.steps, state: state, progress: caughtUp)
        let heart = TypeDiagnostics.make(type: Self.heart, state: state, progress: failed)
        let sleep = TypeDiagnostics.make(type: Self.sleep, state: state, progress: nil)
        let stepsAfterLaunch = TypeDiagnostics.make(type: Self.steps, state: state, progress: nil)

        #expect((steps.anchor, steps.acknowledged, steps.group) == (.caughtUp, 12, "activity"))
        #expect((heart.anchor, heart.lastError) == (.partial, SyncStop.offline.explanation))
        #expect(sleep.anchor == AnchorProgress.none)
        #expect(stepsAfterLaunch.anchor == .saved)
        #expect(TypeDiagnostics.make(type: "HKCategoryTypeIdentifierSyntheticUnmapped", state: nil, progress: nil).group == nil)
    }

    @Test func theModelShowsHealthNextToTheSync() async {
        let inventory = FakeInventory(counts: [Self.steps: 3, Self.heart: 0], asked: [Self.steps])
        var progress = TypeProgress()
        progress.acknowledged = 2
        let model = SyncDiagnosticsModel(
            types: [Self.steps, Self.heart], inventory: inventory, state: { nil }, progress: { [Self.steps: progress] })

        await model.load()
        await model.countAll()

        #expect(model.rows.map(\.type) == [Self.heart, Self.steps])
        let steps = model.rows[1]
        #expect((steps.request, steps.healthCount, steps.acknowledged) == (.asked, 3, 2))
        #expect(steps.range != nil && model.rows[0].range == nil)
        #expect(model.rows[0].request == .notAsked)
    }

    @Test func onlyUnmappedTypesTheAppMayReadAreChecked() async {
        let headache = "HKCategoryTypeIdentifierHeadache"
        let fatigue = "HKCategoryTypeIdentifierFatigue"
        let inventory = FakeInventory(counts: [headache: 1, fatigue: 1], asked: [headache])
        let model = SyncDiagnosticsModel(types: [], inventory: inventory, state: { nil }, progress: { [:] })

        await model.checkUnmapped([fatigue, headache])

        #expect(model.unmappedWithData == [headache])
        #expect(model.unmappedNotChecked == [fatigue])
        #expect(inventory.probes == [headache])
        #expect(HealthTypeCandidates.names.allSatisfy { VS1TypeGroups.group(of: $0) == nil })
    }

    /// Opening the screen reads every type's dates; a tap on "Count" meanwhile used to do nothing.
    @Test(.timeLimit(.minutes(1))) func countingDoesNotWaitForTheDates() async {
        let inventory = FakeInventory(counts: [Self.steps: 3], asked: [Self.steps])
        inventory.holdsDates.withLock { $0 = true }
        let model = SyncDiagnosticsModel(
            types: [Self.steps], inventory: inventory, state: { nil }, progress: { [:] })
        let load = Task { await model.load() }
        while inventory.probes.isEmpty {
            await Task.yield()
        }
        await model.countAll()
        #expect(model.isLoading && model.rows[0].healthCount == 3)
        inventory.holdsDates.withLock { $0 = false }
        await load.value
        #expect(model.rows[0].healthCount == 3 && model.rows[0].range != nil)
    }

    @Test func everyTypeEndsWithACountOrAReason() async {
        let inventory = FakeInventory(counts: [Self.steps: 3, Self.sleep: 1], asked: [Self.steps, Self.heart])
        inventory.failing.withLock { $0 = [Self.heart] }
        let model = SyncDiagnosticsModel(
            types: [Self.steps, Self.heart, Self.sleep], inventory: inventory, state: { nil }, progress: { [:] })
        model.refresh()
        await model.countAll()
        let rows = Dictionary(uniqueKeysWithValues: model.rows.map { ($0.type, $0) })
        #expect(rows[Self.steps]?.healthCount == 3 && rows[Self.steps]?.countError == nil)
        #expect(rows[Self.heart]?.countError == HealthReadError.tookTooLong)
        #expect(rows[Self.sleep]?.countError == HealthReadError.notAsked)
        #expect(model.countedTypes == 3 && !model.isCounting && model.rows.allSatisfy { !$0.isCounting })
    }

    @Test(.timeLimit(.minutes(1))) func aCountThatRunsIntoItsLimitKeepsWhatItSaw() async {
        let inventory = FakeInventory(counts: [Self.steps: 3], asked: [Self.steps])
        inventory.hanging.withLock { $0 = [Self.steps] }
        let model = SyncDiagnosticsModel(
            types: [Self.steps], inventory: inventory, state: { nil }, progress: { [:] },
            countLimit: .milliseconds(500))
        model.refresh()
        await model.countAll()
        #expect(model.rows[0].countError == HealthReadError.tookTooLong)
        #expect(model.rows[0].healthCount == 3)
        #expect(!model.rows[0].isCounting && !model.isCounting && model.countedTypes == 1)
    }
}
