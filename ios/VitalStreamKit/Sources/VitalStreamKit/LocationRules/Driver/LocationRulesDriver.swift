import Foundation

/// Runs `LocationRulesEngine` on the phone: feeds it what the providers report, carries out its decisions, records
/// region exits and track points, and keeps its state. Under Battery saver (the default) or while recording is off it
/// asks no provider for anything, so nothing new runs, and stops what an earlier choice left running. Recording is
/// checked again after every wait, so turning it off meanwhile is never followed by a start, a record or a region.
/// Location and motion values are never logged.
@MainActor
public final class LocationRulesDriver {
    /// How far back the motion history is read on a wake and before a tick.
    public static let historyWindow: TimeInterval = 5 * 60

    private var engine: LocationRulesEngine
    private let log: any ContextEventLog
    private let providers: LocationRulesProviders
    private let store: any LocationRulesStateStore
    private let settings: () -> LocationRuleSettings
    private let isRecording: () -> Bool
    private let now: () -> Date
    private var livePlan: SessionPlan?
    private let diagnostics: LocationDiagnosticsStore?
    /// The start of the session the diagnostics last saw begin; a relaxed session that steps up again is the same one.
    private var diagnosedStart: Date?
    private var lastTrack: (time: Date, fix: LocationFix)?

    public init(
        log: any ContextEventLog,
        providers: LocationRulesProviders,
        store: any LocationRulesStateStore,
        calendar: Calendar,
        settings: @escaping () -> LocationRuleSettings,
        isRecording: @escaping () -> Bool,
        diagnostics: LocationDiagnosticsStore? = nil,
        now: @escaping () -> Date = { Date() }
    ) {
        engine = LocationRulesEngine(state: store.load() ?? LocationRulesState(), calendar: calendar)
        self.diagnostics = diagnostics
        diagnosedStart = engine.state.session?.start
        self.log = log
        self.providers = providers
        self.store = store
        self.settings = settings
        self.isRecording = isRecording
        self.now = now
    }

    public var state: LocationRulesState {
        engine.state
    }

    public var calendar: Calendar {
        engine.calendar
    }

    /// iOS woke the app. A region exit with a fix is recorded as such.
    public func wake(_ reason: WakeReason, fix: LocationFix?) async {
        guard await prepared() else {
            return
        }
        if reason == .regionExit, let fix {
            record(fix, source: .regionExit, kind: nil)
        }
        let history = await providers.motion.samples(from: now().addingTimeInterval(-Self.historyWindow), to: now())
        guard await prepared() else {
            return
        }
        await apply(engine.handle(.wake(reason, fix: fix, motionHistory: history), at: now()))
    }

    /// A live fix; recorded as a track point when the session runs and the spacing allows.
    public func liveFix(_ fix: LocationFix) async {
        guard livePlan != nil, await prepared() else {
            return
        }
        let decision = engine.handle(.fix(fix), at: now())
        if case let .session(plan) = decision.mode {
            recordTrack(fix, spacing: plan.spacing)
        }
        await apply(decision)
    }

    public func liveStationary() async {
        guard livePlan != nil, await prepared() else {
            return
        }
        await apply(engine.handle(.stationary, at: now()))
    }

    public func power(_ power: PowerState) async {
        guard await prepared() else {
            return
        }
        await apply(engine.handle(.power(power), at: now()))
    }

    /// Time passed. The current motion is read first, since a steady walk reports nothing new.
    public func tick() async {
        guard await prepared() else {
            return
        }
        let latest = await providers.motion.samples(from: now().addingTimeInterval(-Self.historyWindow), to: now()).last
        guard await prepared() else {
            return
        }
        if let latest {
            _ = engine.handle(.motion(latest), at: now())
        }
        await apply(engine.handle(.tick, at: now()))
    }

    /// The time zone changed: the day and its cap follow the new one.
    public func setCalendar(_ calendar: Calendar) async {
        engine.calendar = calendar
        await resume()
    }

    /// After a launch or a settings change: carries out what the state asks for now (a running session is started again).
    public func resume() async {
        guard await prepared() else {
            return
        }
        await apply(engine.handle(.tick, at: now()))
    }

    /// The owner chose another preset: Battery saver stops everything this driver runs, another one takes effect now.
    public func settingsChanged() async {
        guard settings().activeRule != nil else {
            await stop()
            return
        }
        await resume()
    }

    /// Stops live updates and the background session, cancels the tick and removes every region, also those set by
    /// an earlier run. The state (today's minutes) is kept.
    public func stop() async {
        providers.live.stop()
        livePlan = nil
        lastTrack = nil
        providers.ticks.schedule(at: nil)
        await providers.regions.clearAll()
    }

    /// Recording is off: everything stops and the state (with its last fix) is erased; the log stays the caller's. The
    /// state goes first, before anything is waited for, so a provider that never answers cannot keep it.
    public func forget() async {
        engine = LocationRulesEngine(calendar: engine.calendar)
        store.erase()
        diagnosedStart = nil
        await stop()
        // After the stop, so nothing it reports is written after the erasing.
        diagnostics?.forget()
    }

    /// The owner or the account turned recording off: the log and the state are erased first, then everything stops.
    public func turnOff() async {
        log.wipe()
        await forget()
    }

    // The settings, taken into the engine; false when nothing may run. A session or a region left from before is then stopped.
    private func prepared() async -> Bool {
        guard mayRun else {
            if livePlan != nil || providers.regions.mayHaveRegion {
                await stop()
            }
            return false
        }
        let chosen = settings()
        if engine.state.settings != chosen {
            _ = engine.handle(.settings(chosen), at: now())
        }
        return true
    }

    private var mayRun: Bool {
        isRecording() && settings().activeRule != nil
    }

    private func apply(_ decision: LocationRulesDecision) async {
        if case let .session(plan) = decision.mode {
            if livePlan?.accuracy != plan.accuracy {
                providers.live.start(accuracy: plan.accuracy)
            }
            livePlan = plan
        } else if livePlan != nil {
            providers.live.stop()
            livePlan = nil
            lastTrack = nil
        }
        if let region = decision.region {
            await providers.regions.set(region)
            // Turned off while the region was being set: it goes again at once.
            guard mayRun else {
                await stop()
                return
            }
        }
        providers.ticks.schedule(at: decision.nextCheck)
        store.save(engine.state)
        noteSession()
    }

    // The battery when a session begins and when it ends, from the power state the engine was given.
    private func noteSession() {
        let start = engine.state.session?.start
        guard start != diagnosedStart else {
            return
        }
        let battery = engine.state.power.batteryLevel
        if diagnosedStart != nil {
            diagnostics?.sessionStopped(battery: battery)
        }
        if start != nil {
            diagnostics?.sessionStarted(battery: battery)
        }
        diagnosedStart = start
    }

    private func recordTrack(_ fix: LocationFix, spacing: TrackingSpacing) {
        if let last = lastTrack, now().timeIntervalSince(last.time) < Double(spacing.seconds),
           fix.distance(to: last.fix) < Double(spacing.meters) {
            return
        }
        lastTrack = (now(), fix)
        record(fix, source: .activity, kind: engine.state.motion.samples.last?.kind.activity)
    }

    private func record(_ fix: LocationFix, source: LocationPayload.Source, kind: ActivityKind?) {
        guard isRecording(), fix.accuracy >= 0 else {
            return
        }
        log.record(ContextEvent(
            time: now(),
            location: LocationPayload(
                latitude: fix.latitude, longitude: fix.longitude, accuracyMeters: fix.accuracy, source: source,
                activityKind: kind, speed: fix.speed >= 0 ? fix.speed : nil)))
    }
}
