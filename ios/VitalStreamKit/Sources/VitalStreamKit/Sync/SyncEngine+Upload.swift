import Foundation

extension SyncEngine {
    /// On a 409 the manifest is fetched and verified again; if the keys moved on, the samples are sealed anew once
    /// (the server refuses those it already holds).
    func upload(_ samples: [HealthSample], group: String, history: Bool = false, run: inout SyncRun) async throws {
        guard !samples.isEmpty else {
            return
        }
        do {
            try await send(samples, group: group, history: history, run: run)
        } catch SyncStop.conflict {
            let fresh = try await verifiedManifest(for: run.record)
            guard fresh.keyEpoch != run.manifest.keyEpoch
                    || fresh.groupKey(for: group) != run.manifest.groupKey(for: group)
            else {
                throw SyncStop.conflict
            }
            run.manifest = fresh
            try await send(samples, group: group, history: history, run: run)
        }
        run.report.uploaded += samples.count
    }

    private func send(_ samples: [HealthSample], group: String, history: Bool, run: SyncRun) async throws {
        guard let key = run.manifest.groupKey(for: group) else {
            throw SyncStop.conflict
        }
        // Context data the owner turned off since it was read is dropped, never sent.
        let samples = samples.filter { source.mayUpload(type: $0.type) }
        guard !samples.isEmpty else {
            return
        }
        let sealer = BatchSealer(manifest: run.manifest, groupKey: key, sourceSalt: run.state.sourceSalt)
        for batch in try sealer.seal(samples) {
            // A sync that was cancelled (a background task out of time) seals and sends nothing more.
            try Task.checkCancellation()
            try requireSamePairing(run.record)
            try await requirePermission(history: history)
            try await uploader.upload(batch)
        }
    }

    /// Nothing sealed under one pairing goes to another one made while the sync ran.
    func requireSamePairing(_ record: PairingRecord) throws {
        guard try pairing() == record else {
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
