import Foundation

extension SyncEngine {
    /// On a 409 the manifest is fetched and verified again; if the keys moved on, the samples are sealed anew once
    /// (the server refuses those it already holds).
    func upload(_ samples: [HealthSample], group: String, run: inout SyncRun) async throws {
        guard !samples.isEmpty else {
            return
        }
        do {
            try await send(samples, group: group, run: run)
        } catch SyncStop.conflict {
            let fresh = try await verifiedManifest(for: run.record)
            guard fresh.keyEpoch != run.manifest.keyEpoch
                    || fresh.groupKey(for: group) != run.manifest.groupKey(for: group)
            else {
                throw SyncStop.conflict
            }
            run.manifest = fresh
            try await send(samples, group: group, run: run)
        }
        run.report.uploaded += samples.count
    }

    private func send(_ samples: [HealthSample], group: String, run: SyncRun) async throws {
        guard let key = run.manifest.groupKey(for: group) else {
            throw SyncStop.conflict
        }
        let sealer = BatchSealer(manifest: run.manifest, groupKey: key, sourceSalt: run.state.sourceSalt)
        for batch in try sealer.seal(samples) {
            // A sync that was cancelled (a background task out of time) seals and sends nothing more.
            try Task.checkCancellation()
            try requireSamePairing(run)
            try await uploader.upload(batch)
        }
    }

    /// Nothing sealed under one pairing goes to another one made while the sync ran, and a run that was given up on
    /// sends nothing once a newer one began.
    func requireSamePairing(_ run: SyncRun) throws {
        try lease.holding(run.lease) {}
        guard try pairing() == run.record else {
            throw SyncStop.notPaired
        }
    }
}
