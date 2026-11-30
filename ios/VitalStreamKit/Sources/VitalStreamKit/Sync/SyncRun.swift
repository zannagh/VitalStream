/// The changing parts of one sync: the verified manifest, the state and the counts.
struct SyncRun {
    let record: PairingRecord
    var manifest: KeyManifest
    var state: SyncState
    var report = SyncReport()
}
