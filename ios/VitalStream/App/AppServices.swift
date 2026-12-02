import HealthKit
import VitalStreamKit

/// The app's long-lived objects, shared by the window and by background launches.
@MainActor
final class AppServices {
    static let shared = AppServices()

    let pairing: PairingStore
    let coordinator: SyncCoordinator
    let background: BackgroundSync
    let consent: SyncConsent
    private let health: HealthAccess
    private let engine: SyncEngine
    private let store: HKHealthStore

    private init() {
        let states = FileSyncStateStore.standard()
        // Unpairing also removes what sync kept for the pairing.
        let credentials = KeychainCredentialStore(onWipe: {
            try? states.delete()
            SyncConsent.forget()
        })
        let store = HKHealthStore()
        let notifier = SystemSyncNotifier()
        let conditions = BulkUploadConditions()
        let consent = SyncConsent(credentials: credentials)
        pairing = PairingStore.system(credentials: credentials)
        let engine = SyncEngine(
            store: credentials,
            // The one object through which the device credential is used.
            device: pairing.deviceSession,
            source: HealthKitChangeSource(store: store),
            states: states,
            onRotation: { await notifier.keysRotated() },
            bulkAllowed: { await conditions.allowed() })
        self.engine = engine
        self.store = store
        coordinator = SyncCoordinator(
            engine: engine, owner: SystemOwnerAuthenticator(), notifier: notifier,
            isEnabled: { consent.isGiven })
        background = BackgroundSync(coordinator: coordinator, scheduler: SystemBackgroundScheduler())
        health = HealthAccess(store: store)
        self.consent = consent
    }

    /// The diagnostics screen's model: Health's contents next to the sync's progress, on this iPhone only.
    func diagnostics() -> SyncDiagnosticsModel {
        SyncDiagnosticsModel(
            types: HealthTypeCatalog.readable.keys.sorted(), inventory: HealthKitInventory(store: store),
            state: { [engine] in engine.savedState() }, progress: { [engine] in engine.progress() })
    }

    func launch() {
        SystemBackgroundScheduler.register(background)
        coordinator.loadSaved()
        // Also without consent: an observer with nothing to do completes at once.
        health.observe(coordinator)
        if consent.isGiven {
            background.scheduleAll()
        }
    }

    /// Asks for read access, then turns syncing on for the current pairing.
    func startSyncing() async throws {
        try await health.requestReadAccess()
        consent.give()
        health.observe(coordinator)
        await health.enableBackgroundDelivery()
        background.scheduleAll()
        await coordinator.sync()
    }
}
