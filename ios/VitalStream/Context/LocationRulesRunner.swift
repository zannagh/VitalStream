import CoreLocation
import Foundation
import VitalStreamKit

/// The location rules on this iPhone: the engine's driver with the region monitor, motion history, live session,
/// power conditions and ticker, and the time zone it counts days in. Under Battery saver nothing of it runs, and every
/// preset counts as Battery saver while the app lacks the `location` background mode (it comes with the preset picker).
/// A stored preset that does not decode is Battery saver too, which removes a region left from it.
@MainActor
final class LocationRulesRunner {
    private let regions = DepartureRegionKeeper(
        open: { await CLRegionMonitorHandle.open() },
        isSet: { ContextSettings.regionSet },
        storeSet: { ContextSettings.regionSet = $0 })
    private let session = ActivitySessionUpdates()
    private let power = PowerConditions()
    private let ticker = RulesTicker()
    private let driver: LocationRulesDriver
    private let lastLocation: @MainActor () -> CLLocation?
    private var zoneObserver: (any NSObjectProtocol)?

    init(log: any ContextEventLog, lastLocation: @escaping @MainActor () -> CLLocation?) {
        driver = LocationRulesDriver(
            log: log,
            providers: LocationRulesProviders(regions: regions, motion: MotionActivityHistory(), live: session, ticks: ticker),
            store: FileLocationRulesStateStore.standard(), calendar: .current,
            settings: { Self.backgroundLocation ? ContextSettings.locationRules : .default }, isRecording: { ContextSettings.isRecording },
            diagnostics: ContextSettings.diagnostics)
        self.lastLocation = lastLocation
        regions.onExit = { [weak self] in self?.regionExited() }
        session.onFix = { [weak self] fix in Task { await self?.driver.liveFix(fix) } }
        session.onStationary = { [weak self] in Task { await self?.driver.liveStationary() } }
        power.onChange = { [weak self] state in Task { await self?.driver.power(state) } }
        ticker.onTick = { [weak self] in await self?.driver.tick() }
    }

    /// Session minutes counted today, as the engine counts them against the daily cap.
    var minutesToday: Int {
        Int(driver.state.usage.seconds(on: LocalDay(Date(), calendar: driver.calendar)) / 60)
    }

    /// Whether the app may keep location updates going in the background.
    static let backgroundLocation = (Bundle.main.object(forInfoDictionaryKey: "UIBackgroundModes") as? [String])?.contains("location") == true

    func start() {
        power.start()
        if zoneObserver == nil {
            zoneObserver = NotificationCenter.default.addObserver(forName: .NSSystemTimeZoneDidChange, object: nil, queue: .main) { [weak self] _ in
                Task { @MainActor in await self?.driver.setCalendar(.current) }
            }
        }
        let current = power.current
        Task {
            await regions.resume()
            await driver.power(current)
            await driver.resume()
        }
    }

    /// Recording is off: live updates, background session, tick and every region end, and the state is erased.
    func stop() {
        power.stop()
        zoneObserver.map(NotificationCenter.default.removeObserver)
        zoneObserver = nil
        Task { await driver.forget() }
    }

    /// The owner turned recording off: as `stop()`, and the log is wiped too.
    func turnOff() {
        stop()
        Task { await driver.turnOff() }
    }

    /// The owner picked another preset.
    func settingsChanged() {
        Task { await driver.settingsChanged() }
    }

    /// A significant change or a visit departure woke the app.
    func woke(_ reason: WakeReason, fix: LocationFix) {
        Task { await driver.wake(reason, fix: fix) }
    }

    // The fix iOS last had, if it is recent: a region exit brings none of its own.
    private func regionExited() {
        let fix = lastLocation().flatMap { abs($0.timestamp.timeIntervalSinceNow) < 300 ? LocationFix($0) : nil }
        Task { await driver.wake(.regionExit, fix: fix) }
    }
}
