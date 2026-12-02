import Foundation
import Observation

/// The phone's side of the write queue. `poll` runs inside the serialized sync (`SyncEngine.run`), never on a loop of
/// its own: it reports what was left unreported, fetches, verifies each item against the phone's own rules and the
/// ledger, applies what needs no confirmation and queues the rest for the owner. `confirm` and `decline` are the
/// owner's answers.
@MainActor
@Observable
public final class WriteQueue: WriteQueuePolling {
    /// Items waiting for the owner, oldest first.
    public private(set) var pending: [VerifiedWrite] = []
    /// Why the last confirmation did not go through.
    public private(set) var failure: String?
    public private(set) var isWorking = false

    @ObservationIgnored private let client: WriteQueueClient
    @ObservationIgnored private let verifier: WriteVerifier
    @ObservationIgnored private let ledger: WriteLedger
    @ObservationIgnored private let applier: any WriteApplying
    @ObservationIgnored private let owner: any OwnerAuthenticating
    @ObservationIgnored private let notifier: (any WriteNotifying)?
    @ObservationIgnored private let now: @Sendable () -> Date
    /// Ids being applied right now: a re-lease must not queue or apply them a second time.
    @ObservationIgnored private var inFlight: Set<UUID> = []
    @ObservationIgnored private var lastContext: WriteContext?

    public init(
        client: WriteQueueClient, verifier: WriteVerifier, ledger: WriteLedger, applier: any WriteApplying,
        owner: any OwnerAuthenticating, notifier: (any WriteNotifying)? = nil,
        now: @escaping @Sendable () -> Date = { Date() }
    ) {
        self.client = client
        self.verifier = verifier
        self.ledger = ledger
        self.applier = applier
        self.owner = owner
        self.notifier = notifier
        self.now = now
    }

    /// Forgets what waits (unpairing): nothing verified for one pairing may be applied under another.
    public func reset() {
        pending = []
        lastContext = nil
    }

    public func poll(_ context: WriteContext) async {
        if let last = lastContext, last != context {
            pending = []
        }
        lastContext = context
        ledger.prune(now: now())
        await reportLeftovers()
        guard let items = try? await client.fetch() else {
            return
        }
        let before = pending.count
        for item in items {
            await handle(item, context: context)
        }
        if pending.count > before {
            await notifier?.writesWaiting(count: pending.count)
        }
    }

    /// The owner confirms: Face ID or passcode where required, then the write.
    public func confirm(_ id: UUID) async {
        guard !isWorking, let write = pending.first(where: { $0.id == id }) else {
            return
        }
        isWorking = true
        failure = nil
        defer { isWorking = false }
        if now().timeIntervalSince1970 * 1000 >= Double(write.expiresAtMs) {
            pending.removeAll { $0.id == id }
            failure = "This write expired before it was confirmed."
            return
        }
        if write.needsOwnerAuthentication, await !owner.authenticate(reason: "Confirm a write to Apple Health.") {
            failure = "Face ID or the passcode did not confirm it."
            return
        }
        pending.removeAll { $0.id == id }
        inFlight.insert(id)
        defer { inFlight.remove(id) }
        await apply(write, confirmed: true)
    }

    public func decline(_ id: UUID) async {
        guard let write = pending.first(where: { $0.id == id }) else {
            return
        }
        pending.removeAll { $0.id == id }
        await finish(.rejected(.declined), of: write.id, expiresAtMs: write.expiresAtMs)
    }

    private func handle(_ item: QueuedWrite, context: WriteContext) async {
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
            let write = try verifier.verify(item, context: context) { ledger.hasConfirmed(credential: $0, type: $1) }
            if write.needsConfirmation {
                pending.append(write)
            } else {
                await apply(write, confirmed: false)
            }
        } catch {
            await finish(.rejected(error), of: item.id, expiresAtMs: item.expiresAtMs)
        }
    }

    private func apply(_ write: VerifiedWrite, confirmed: Bool) async {
        let outcome: WriteOutcome
        do {
            let ledger = ledger
            outcome = .applied(sample: try await applier.apply(write) { ledger.didApply($0) })
            if confirmed {
                ledger.markConfirmed(credential: write.credentialId, type: write.type)
            }
        } catch let reason as WriteRejection {
            outcome = .rejected(reason)
        } catch {
            outcome = .rejected(.failed)
        }
        await finish(outcome, of: write.id, expiresAtMs: write.expiresAtMs)
    }

    /// Remembers the outcome, then tells the server; a report that fails now is repeated by the next poll.
    private func finish(_ outcome: WriteOutcome, of id: UUID, expiresAtMs: Int64) async {
        if ledger.outcome(of: id) == nil {
            // An unverified item's expiry is not trusted past the longest a real one lives (14 days).
            let latest = Int64(now().addingTimeInterval(15 * 86400).timeIntervalSince1970 * 1000)
            ledger.record(outcome, of: id, expiresAtMs: min(expiresAtMs, latest))
        }
        if (try? await client.report(outcome, of: id)) != nil {
            ledger.markReported(id)
        }
    }

    private func reportLeftovers() async {
        for (id, outcome) in ledger.unreported() where (try? await client.report(outcome, of: id)) != nil {
            ledger.markReported(id)
        }
    }
}
