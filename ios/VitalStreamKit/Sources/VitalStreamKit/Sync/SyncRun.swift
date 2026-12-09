import Foundation

/// The changing parts of one sync: the verified manifest, the state and the counts.
struct SyncRun {
    let record: PairingRecord
    var manifest: KeyManifest
    var state: SyncState
    let lease: UUID
    /// How often "Sync now" had ended pauses when this run's context pause was read or set (see `SyncEngine.save`).
    var pauseClears: Int
    /// Types Health did not answer for in time; the rest of this sync leaves them out.
    var timedOut: Set<String> = []
    /// Groups this run left out (the server refused them, context data off): their history re-sync is not complete.
    var leftOut: Set<String> = []
    /// Health did not answer for so many types that it is not asked for more in this sync.
    var healthIsSilent: Bool {
        timedOut.count >= HealthLimits.timeoutsPerSync
    }

    var report = SyncReport()
}
