import Foundation

extension WriteQueue {
    func handle(_ item: QueuedWrite, context: WriteContext) async {
        if let known = ledger.outcome(of: item.id) {
            // Replay: report the same outcome again, never apply or ask a second time.
            await finish(known, of: item.id, expiresAtMs: item.expiresAtMs)
            return
        }
        guard !verifier.isExpired(item), !pending.contains(where: { $0.id == item.id }), !inFlight.contains(item.id)
        else {
            return
        }
        do {
            let ledger = ledger
            let write = try verifier.verify(item, context: context) {
                ledger.hasConfirmed(credential: $0, type: $1, operation: $2)
            }
            try takeClientWrite(write)
            if write.needsConfirmation {
                hold(write)
            } else if overCap(write.credentialId) {
                hold(write.requiringConfirmation())
            } else {
                // A poll that was given up on may still be applying it when the next one gets the same item.
                inFlight.insert(write.id)
                defer { inFlight.remove(write.id) }
                await apply(write, confirmed: false)
            }
        } catch WriteRejection.unavailable {
            // Not a decision: the next sync looks again.
            return
        } catch {
            await finish(.rejected(error), of: item.id, expiresAtMs: item.expiresAtMs)
        }
    }

    // Under phone keys the same signed write must not be taken twice, whatever id the server gives it.
    private func takeClientWrite(_ write: VerifiedWrite) throws(WriteRejection) {
        guard let key = write.clientKey, let until = write.clientKeyUntilMs else { return }
        guard !ledger.sawClientWrite(key) else { throw .notAllowed }
        do {
            try ledger.noteClientWrite(key, untilMs: until)
        } catch {
            throw .failed
        }
    }

    private func overCap(_ credential: UUID) -> Bool {
        ledger.autoApplied(credential: credential, since: now().addingTimeInterval(-86400)) >= Self.autoAppliedPerDay
    }

    func apply(_ write: VerifiedWrite, confirmed: Bool) async {
        let outcome: WriteOutcome
        do {
            let ledger = ledger
            let sample = try await applier.apply(write) { ledger.didApply($0) }
            outcome = .applied(sample: sample)
            // A ledger that cannot save is a failed apply: the sample exists, but nothing may follow on top of it.
            try ledger.record(outcome, of: write.id, expiresAtMs: write.expiresAtMs)
            if confirmed {
                try ledger.markConfirmed(credential: write.credentialId, type: write.type, operation: write.operation)
            } else {
                try ledger.noteAutoApplied(credential: write.credentialId, at: now())
            }
        } catch WriteRejection.unavailable {
            // Retryable (no key, Health locked): back to the owner, or the next sync for an unasked item.
            if confirmed, !isExpired(write) {
                hold(write)
                failure = "Apple Health is not available right now. Try again in a moment."
            }
            return
        } catch let reason as WriteRejection {
            await finish(.rejected(reason), of: write.id, expiresAtMs: write.expiresAtMs)
            return
        } catch {
            failure = "The record of applied writes could not be saved, so writing stopped."
            await finish(.rejected(.failed), of: write.id, expiresAtMs: write.expiresAtMs)
            return
        }
        await finish(outcome, of: write.id, expiresAtMs: write.expiresAtMs)
    }

    /// Remembers the outcome, then tells the server; a report that fails now is repeated by the next poll. The signed
    /// expiry is kept as it is; only an item that failed its signature has none to trust, and is clipped.
    func finish(_ outcome: WriteOutcome, of id: UUID, expiresAtMs: Int64) async {
        if ledger.outcome(of: id) == nil {
            let latest = Int64(now().addingTimeInterval(15 * 86400).timeIntervalSince1970 * 1000)
            let kept = outcome.rejection == .badSignature ? min(expiresAtMs, latest) : expiresAtMs
            try? ledger.record(outcome, of: id, expiresAtMs: kept)
        }
        if (try? await client.report(outcome, of: id)) != nil {
            ledger.markReported(id)
        }
    }

    func reportLeftovers() async {
        for (id, outcome) in ledger.unreported() where (try? await client.report(outcome, of: id)) != nil {
            ledger.markReported(id)
        }
    }
}
