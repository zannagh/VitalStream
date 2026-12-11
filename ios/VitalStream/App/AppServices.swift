import CryptoKit
import HealthKit
import MetricKit
import UIKit
import VitalStreamKit

/// The app's long-lived objects, shared by the window and by background launches.
@MainActor
final class AppServices {
    static let shared = AppServices()

    let pairing: PairingStore
    let coordinator: SyncCoordinator
    let background: BackgroundSync
    /// Background wakes (Health updates, background tasks, unlocks) and their log.
    let wakes: SyncWakes
    let consent: SyncConsent
    let writes: WriteQueue
    let lock: AppLock
    let lockPresenter: LockWindowPresenter
    let notices: NoticeCenter
    let breadcrumb = CrashBreadcrumb.standard()
    /// The server picked on the first screen; the build's default unless the person chose their own.
    let serverChoice = ServerChoice(configured: AppInfo.defaultServer)
    private let health: HealthAccess
    private let engine: SyncEngine

    /// Where this iPhone's history re-sync under phone keys stands, or nil.
    var historyResync: HistoryResyncProgress? { engine.historyResync() }
    private let store: HKHealthStore
    private var diagnosticsModel: SyncDiagnosticsModel?
    let conditions: NetworkConditions
    let context: ContextCollector

    private init() {
        let states = FileSyncStateStore.standard()
        // Unpairing also removes what sync kept for the pairing.
        let ledger = WriteLedger.standard()
        let credentials = KeychainCredentialStore(onWipe: {
            try? states.delete()
            ledger.wipe()
            Task { @MainActor in
                AppServices.shared.writes.reset()
                AppServices.shared.notices.reset()
                ContextSettings.isEnabled = false
                ContextSettings.accountAllows = false
                AppServices.shared.context.turnOff()
            }
            SyncConsent.forget()
            LastSyncError.forget(.standard)
            SeenNotices(defaults: .standard).forget()
            Task { @MainActor in await AppServices.shared.stopSyncing() }
        })
        // A reinstall keeps the Keychain but loses the ledger: the old pairing must not carry on without it.
        if InstallMarker.isReinstall(store: credentials, defaults: .standard) {
            try? credentials.wipe()
        }
        let store = HKHealthStore()
        let notifier = SystemSyncNotifier()
        MobileDataStore.apply()
        let conditions = NetworkConditions()
        let contextLog = FileContextEventLog.standard()
        context = ContextCollector(log: contextLog)
        MXMetricManager.shared.add(LocationMetrics.shared)
        self.conditions = conditions
        let consent = SyncConsent(credentials: credentials)
        pairing = PairingStore.system(credentials: credentials)
        let owner = SystemOwnerAuthenticator()
        let writes = WriteQueue(
            client: WriteQueueClient(device: pairing.deviceSession),
            verifier: WriteVerifier(deviceKey: {
                (try? credentials.read(.deviceKey)).flatMap { try? Curve25519.KeyAgreement.PrivateKey(rawRepresentation: $0) }
            }),
            ledger: ledger, applier: HealthKitWriter(store: store), owner: owner, notifier: SystemWriteNotifier())
        let engine = SyncEngine(
            store: credentials,
            // The one object through which the device credential is used.
            device: pairing.deviceSession,
            source: ContextChangeSource(
                base: HealthKitChangeSource(store: store, optedIn: { OptInStore.groups }), log: contextLog,
                isEnabled: { ContextSettings.isRecording },
                marks: WorkoutMarkReader(routes: HealthKitRouteEnds(store: store), state: ContextSettings.workoutMarks)),
            states: states,
            onRotation: { await notifier.keysRotated() },
            onContextAllowed: { report in
                // Under the run lease: a replaced or late report changes nothing.
                await report.apply(
                    storeOff: {
                        // The account turned it off: nothing more is recorded or sent, and nothing recorded is kept.
                        ContextSettings.accountAllows = false
                        contextLog.wipe()
                        ContextSettings.workoutMarks.reset()
                    },
                    storeOn: { ContextSettings.accountAllows = true },
                    // Starts or stops location and device recording by the stored switches, also when this runs late.
                    matchStored: {
                        // This is the thread that records: nothing slips in behind this second erase.
                        contextLog.wipeUnlessAllowed(ContextSettings.accountAllows)
                        AppServices.shared.context.apply()
                    })
            },
            permission: { await conditions.permission(setting: MobileDataStore.setting) },
            // The one sync also looks at the write queue; there is no second loop.
            writes: writes,
            breadcrumb: breadcrumb,
            // When this phone holds the account's keys, it syncs under its own manifest.
            phoneKeys: (try? PhoneMoveView.folder()).map { folder in
                PhoneSyncKeySource(folder: folder, protectedDataAvailable: { UIApplication.shared.isProtectedDataAvailable })
            })
        self.engine = engine
        self.store = store
        coordinator = SyncCoordinator(
            engine: engine, owner: owner, notifier: notifier, defaults: .standard,
            isEnabled: { consent.isGiven })
        let wakes = SyncWakes(
            coordinator: coordinator, log: WakeLog(defaults: .standard),
            protectedDataAvailable: { UIApplication.shared.isProtectedDataAvailable }, holdTime: BackgroundTimeHold.hold,
            timeLeft: { UIApplication.shared.backgroundTimeRemaining },
            // A refresh soon, so that one is likely to run shortly after the unlock.
            onLocked: { AppServices.shared.background.scheduleRefreshSoon() })
        self.wakes = wakes
        background = BackgroundSync(coordinator: coordinator, wakes: wakes, scheduler: SystemBackgroundScheduler())
        health = HealthAccess(store: store)
        // A sync that waited for Wi-Fi or power goes on when either arrives.
        conditions.whenImproved { Task { @MainActor in await AppServices.shared.coordinator.sync() } }
        self.consent = consent
        self.writes = writes
        let lock = AppLock(owner: owner)
        self.lock = lock
        lockPresenter = LockWindowPresenter(lock: lock)
        notices = NoticeCenter(
            source: NoticeClient(device: pairing.deviceSession), log: SeenNotices(defaults: .standard),
            onUnpaired: {
                // The phone keys this iPhone held are retired with the pairing: archived, and deleted if it handed them over.
                AppServices.shared.pairing.serverUnpairedThisPhone(
                    slotFolder: try? PhoneMoveView.folder(), protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
            })
    }

    /// The diagnostics screen's model: Health's contents next to the sync's progress, on this iPhone only. Kept, so
    /// that a screen opened again shows the running count instead of starting a second one. Other types get a new one
    /// once nothing is being counted.
    func diagnostics() -> SyncDiagnosticsModel {
        let types = HealthTypeCatalog.names(optedIn: OptInStore.groups)
        if let model = diagnosticsModel, model.isCounting || model.reads(types) {
            return model
        }
        let model = SyncDiagnosticsModel(
            types: types, inventory: HealthKitInventory(store: store),
            state: { [engine] in engine.savedState() }, progress: { [engine] in engine.progress() })
        diagnosticsModel = model
        return model
    }

    /// What Health holds, for the settings screen's permission summary. Read on this iPhone only.
    func healthInventory() -> any HealthInventory {
        HealthKitInventory(store: store)
    }

    /// Unpairing: no timer, no observer, no background delivery and no scheduled run is left for the old pairing.
    func stopSyncing() async {
        await SyncShutdown(coordinator: coordinator, background: background, stopHealth: { [health] in await health.stop() })
            .run()
    }

    func launch() {
        breadcrumb.begin(.launch)
        defer { breadcrumb.end(.launch) }
        SystemBackgroundScheduler.register(background)
        coordinator.loadSaved()
        context.apply()
        // Also without consent: an observer with nothing to do completes at once.
        health.observe(wakes)
        if consent.isGiven {
            background.scheduleAll()
            // At every launch: the system may have dropped it (an update, a restore), and nothing else turns it on again.
            Task { await enableBackgroundDelivery() }
        }
        // A wake that found the iPhone locked syncs once it is unlocked.
        _ = NotificationCenter.default.addObserver(
            forName: UIApplication.protectedDataDidBecomeAvailableNotification, object: nil, queue: .main
        ) { _ in
            Task { @MainActor in await AppServices.shared.wakes.protectedDataBecameAvailable() }
        }
    }

    private func enableBackgroundDelivery() async {
        wakes.log.noteDelivery(refused: await health.enableBackgroundDelivery())
    }

    /// Asks again for read access, for types that came with an update and were never asked for (the system sheet lists
    /// only those), then observes them too and syncs. Types already answered are not asked again.
    func allowNewTypes() async throws {
        try await requestReadAccess()
        health.observe(wakes)
        await enableBackgroundDelivery()
        await coordinator.sync()
    }

    /// Asks for read access, then turns syncing on for the current pairing.
    func startSyncing() async throws {
        try await requestReadAccess()
        consent.give()
        health.observe(wakes)
        await enableBackgroundDelivery()
        background.scheduleAll()
        await coordinator.sync()
    }

    /// The demo's request for read access: the system sheet only. No consent, observer, background delivery or sync.
    func requestReadAccessForDemo() async throws {
        try await requestReadAccess()
    }

    /// Read access to workout routes only, for a workout's start and end events: what context data needs from Health.
    /// Nothing else is asked for and no sync starts here.
    func allowWorkoutRoutes() async throws {
        try await HealthAuthorization(store: store).requestRead([HKSeriesType.workoutRoute()])
    }

    /// Whether Health was never asked for workout routes, so the context settings offer to ask.
    func workoutRoutesNotAsked() async -> Bool {
        await HealthAuthorization(store: store).requestStatus(read: [HKSeriesType.workoutRoute()]) == .notAsked
    }

    private func requestReadAccess() async throws {
        breadcrumb.begin(.permissions)
        defer { breadcrumb.end(.permissions) }
        try await health.requestReadAccess()
    }
}
