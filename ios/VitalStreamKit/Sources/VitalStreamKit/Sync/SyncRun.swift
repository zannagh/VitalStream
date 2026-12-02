import Foundation

/// The changing parts of one sync: the verified manifest, the state and the counts.
struct SyncRun {
    let record: PairingRecord
    var manifest: KeyManifest
    var state: SyncState
    let lease: UUID
    /// Types Health did not answer for in time; the rest of this sync leaves them out.
    var timedOut: Set<String> = []
    var report = SyncReport()
}
