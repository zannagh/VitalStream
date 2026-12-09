import Foundation

extension SyncEngine {
    /// Where the history re-sync stands, or nil when none was started.
    public func historyResync() -> HistoryResyncProgress? {
        guard let state = (try? states.load()).flatMap({ $0 }), let epoch = state.historyResyncEpoch else {
            return nil
        }
        return HistoryResyncProgress(
            keyEpoch: epoch, groups: state.resync,
            deferredTypes: Dictionary(uniqueKeysWithValues: state.resync.keys.map { ($0, state.deferredTypes(of: $0)) }))
    }

    /// Under phone keys, once per key epoch: the server's count of older records per group first, then a full re-scan.
    /// Without the count the re-sync waits for the next sync, so a phone never compares against a number it did not see.
    func beginHistoryResync(_ run: inout SyncRun) async {
        let keyEpoch = run.manifest.keyEpoch
        guard run.state.historyResyncEpoch != keyEpoch,
              let status = try? await PhoneHistoryControl(device: device).status(), status.keyEpoch == keyEpoch
        else {
            return
        }
        run.state.startHistoryResync(
            keyEpoch: keyEpoch, now: now(), baseline: Dictionary(uniqueKeysWithValues: status.groups.map { ($0.group, $0.olderSamples) }))
    }
}
