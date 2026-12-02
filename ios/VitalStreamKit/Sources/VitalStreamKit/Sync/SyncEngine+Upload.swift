import Foundation

extension SyncEngine {
    /// On a 409 the manifest is fetched and verified again; if the keys moved on, the samples are sealed anew once
    /// (the server refuses those it already holds).
    func upload(_ samples: [HealthSample], group: String, history: Bool = false, run: inout SyncRun) async throws {
        guard !samples.isEmpty else {
            return
        }
        let sent: Int
        do {
            sent = try await send(samples, group: group, history: history, run: run)
        } catch SyncStop.conflict {
            let fresh = try await verifiedManifest(for: run.record)
            guard fresh.keyEpoch != run.manifest.keyEpoch
                    || fresh.groupKey(for: group) != run.manifest.groupKey(for: group)
            else {
                throw SyncStop.conflict
            }
            run.manifest = fresh
            sent = try await send(samples, group: group, history: history, run: run)
        }
        run.report.uploaded += sent
    }

    /// Returns how many samples were sent: those dropped because they may no longer go are not counted.
    private func send(_ samples: [HealthSample], group: String, history: Bool, run: SyncRun) async throws -> Int {
        guard let key = run.manifest.groupKey(for: group) else {
            throw SyncStop.conflict
        }
        let sealer = BatchSealer(manifest: run.manifest, groupKey: key, sourceSalt: run.state.sourceSalt)
        var sent = 0
        for batch in try sealer.seal(samples) {
            // A sync that was cancelled (a background task out of time) seals and sends nothing more.
            try Task.checkCancellation()
            try await requirePermission(history: history)
            // Asked for every batch: context data the owner turned off since it was read is dropped, never sent.
            guard batch.samples.allSatisfy({ source.mayUpload(type: $0.type) }) else {
                continue
            }
            // Last before the request: nothing awaits between this and the upload.
            try requireSamePairing(run)
            try await uploader.upload(batch)
            sent += batch.samples.count
        }
        return sent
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
