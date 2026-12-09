import Foundation

extension SyncEngine {
    /// On a 409 the manifest is fetched and verified again; if the keys moved on, the samples are sealed anew once
    /// (the server refuses those it already holds). If the new manifest no longer lists a context group, the owner
    /// turned context data off while this sync ran: only that data waits, as after a 423.
    func upload(_ samples: [HealthSample], group: String, history: Bool = false, run: inout SyncRun) async throws {
        guard !samples.isEmpty else {
            return
        }
        let sent: (count: Int, resealed: Int)
        do {
            sent = try await send(samples, group: group, history: history, run: run)
        } catch SyncStop.contextOff {
            // Told now, not at the next run: recording must stop. If the manifest cannot be had, the next run does it.
            if let fresh = try? await syncKeys(for: run.record).manifest {
                try await noteContextSwitch(fresh, for: run.record, lease: run.lease)
            }
            throw SyncStop.contextOff
        } catch SyncStop.conflict {
            let fresh = try await syncKeys(for: run.record).manifest
            if Self.contextGroups.contains(group), fresh.groupKey(for: group) == nil {
                run.manifest = fresh
                try await noteContextSwitch(fresh, for: run.record, lease: run.lease)
                throw SyncStop.contextOff
            }
            guard fresh.keyEpoch != run.manifest.keyEpoch
                    || fresh.groupKey(for: group) != run.manifest.groupKey(for: group)
            else {
                throw SyncStop.conflict
            }
            run.manifest = fresh
            sent = try await send(samples, group: group, history: history, run: run)
        }
        run.report.uploaded += sent.count
        run.state.resync[group]?.resealed += sent.resealed
    }

    /// Returns how many samples were sent (those dropped because they may no longer go are not counted), and how many of
    /// them the server sealed again in place.
    private func send(_ samples: [HealthSample], group: String, history: Bool, run: SyncRun) async throws -> (count: Int, resealed: Int) {
        guard let key = run.manifest.groupKey(for: group) else {
            throw SyncStop.conflict
        }
        let sealer = BatchSealer(manifest: run.manifest, groupKey: key, sourceSalt: run.state.sourceSalt)
        var (sent, resealed) = (0, 0)
        for batch in try sealer.seal(samples) {
            // A sync that was cancelled (a background task out of time) seals and sends nothing more.
            try Task.checkCancellation()
            try await requirePermission(history: history)
            // Asked before every attempt: context data the owner turned off since it was read is dropped, never sent.
            let uploaded = try await uploader.upload(batch) {
                // The one wait comes first: nothing awaits between the checks below and the send.
                try await requirePermission(history: history)
                guard batch.samples.allSatisfy({ source.mayUpload(type: $0.type) }) else {
                    return false
                }
                try requireSamePairing(run)
                return true
            }
            if let again = uploaded {
                sent += batch.samples.count
                resealed += again
            }
        }
        return (sent, resealed)
    }

    /// Nothing sealed under one pairing goes to another one made while the sync ran, and a run that was given up on
    /// sends nothing once a newer one began.
    func requireSamePairing(_ run: SyncRun) throws {
        try lease.holding(run.lease) {}
        guard try pairing() == run.record else {
            throw SyncStop.notPaired
        }
    }

    /// The setting is looked at again before every request: the network may have changed since the sync began.
    func requirePermission(history: Bool) async throws {
        let allowed = await permission()
        guard allowed.recent else {
            throw SyncStop.mobileDataOff
        }
        guard !history || allowed.history else {
            throw SyncStop.waitingForWiFiOrPower
        }
    }
}
