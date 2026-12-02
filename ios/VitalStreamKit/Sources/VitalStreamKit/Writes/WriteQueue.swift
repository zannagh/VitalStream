import Foundation
import Observation

/// The phone's side of the write queue. `poll` runs inside the serialized sync (`SyncEngine.run`), never on a loop of
/// its own: it reports what was left unreported, fetches, verifies each item against the phone's own rules and the
/// ledger, applies what needs no confirmation and queues the rest for the owner. `confirm` and `decline` are the
/// owner's answers. While the ledger cannot be trusted (`blocked`) nothing is fetched, asked or applied.
@MainActor
@Observable
public final class WriteQueue: WriteQueuePolling {
    /// Unasked writes of one credential per day; above it, items wait for the owner.
    public static let autoAppliedPerDay = 200

    /// Items waiting for the owner, oldest first.
    public private(set) var pending: [VerifiedWrite] = []
    /// Why the last confirmation did not go through.
    public internal(set) var failure: String?
    public internal(set) var isWorking = false
    /// Why the queue is stopped, when it is; the owner pairs again to continue.
    public private(set) var blocked: String?

    @ObservationIgnored let client: WriteQueueClient
    @ObservationIgnored let verifier: WriteVerifier
    @ObservationIgnored let ledger: WriteLedger
    @ObservationIgnored let applier: any WriteApplying
    @ObservationIgnored let owner: any OwnerAuthenticating
    @ObservationIgnored let notifier: (any WriteNotifying)?
    @ObservationIgnored let now: @Sendable () -> Date
    /// Ids being applied right now: a re-lease must not queue or apply them a second time.
    @ObservationIgnored var inFlight: Set<UUID> = []
    @ObservationIgnored var lastContext: WriteContext?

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
        blocked = ledger.problem
    }

    /// Forgets what waits (unpairing): nothing verified for one pairing may be applied under another. The ledger was
    /// wiped with the pairing, so a lost one is replaced too.
    public func reset() {
        pending = []
        lastContext = nil
        blocked = ledger.problem
    }

    public func poll(_ context: WriteContext) async {
        blocked = ledger.problem
        guard blocked == nil else {
            pending = []
            return
        }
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

    /// The owner confirms: Face ID or the passcode, then the write. Face ID can take a while, so afterwards the item
    /// must still be waiting, the pairing the same and the item unexpired.
    public func confirm(_ id: UUID) async {
        guard !isWorking, blocked == nil, let write = pending.first(where: { $0.id == id }) else {
            return
        }
        isWorking = true
        failure = nil
        defer { isWorking = false }
        let context = lastContext
        guard !isExpired(write) else {
            pending.removeAll { $0.id == id }
            failure = "This write expired before it was confirmed."
            return
        }
        guard await owner.authenticate(reason: "Confirm a write to Apple Health.") else {
            failure = "Face ID or the passcode did not confirm it."
            return
        }
        guard pending.contains(where: { $0.id == id }), lastContext == context, ledger.isUsable else {
            failure = "This write is no longer waiting."
            return
        }
        guard !isExpired(write) else {
            pending.removeAll { $0.id == id }
            failure = "This write expired before it was confirmed."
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

    func isExpired(_ write: VerifiedWrite) -> Bool {
        now().timeIntervalSince1970 * 1000 >= Double(write.expiresAtMs)
    }

    func hold(_ write: VerifiedWrite) {
        pending.append(write)
    }
}
