import Foundation

/// An item that passed every check of `WriteVerifier`: what the owner is shown and what is written to HealthKit.
public struct VerifiedWrite: Equatable, Identifiable, Sendable {
    public enum Action: Equatable, Sendable {
        /// Save one sample. `cycleStart` is set for menstrual flow only: whether the sample begins a cycle.
        case create(value: Double, unit: String?, start: Date, end: Date, cycleStart: Bool?)
        /// Delete the sample `target`, written earlier by this credential through this app.
        case delete(target: UUID)
    }

    public let id: UUID
    public let credentialId: UUID
    /// The consumer's name, as the payload carries it. Display text only; it is never an identity.
    public let consumer: String
    public let type: String
    /// The stronger of the signed tier and this phone's own.
    public let tier: WriteTier
    public let expiresAtMs: Int64
    /// Whether the owner must confirm this item before it is written (restricted types, `every`, and a first use).
    public let needsConfirmation: Bool
    public let action: Action
    /// Under phone keys: `"<credential>/<client idempotency key>"`, which the ledger keeps until `clientKeyUntilMs` so the
    /// same signed write handed out again under another id is refused.
    let clientKey: String?
    let clientKeyUntilMs: Int64?

    /// Every confirmation is Face ID or the passcode, not a tap: a first use is the one that can be abused.
    public var needsOwnerAuthentication: Bool {
        needsConfirmation
    }

    /// `create` or `delete`.
    public var operation: String {
        if case .delete = action {
            return "delete"
        }
        return "create"
    }

    /// The same item, held for the owner (for example above the daily cap of unasked writes).
    func requiringConfirmation() -> VerifiedWrite {
        VerifiedWrite(
            id: id, credentialId: credentialId, consumer: consumer, type: type, tier: tier, expiresAtMs: expiresAtMs,
            needsConfirmation: true, action: action, clientKey: clientKey, clientKeyUntilMs: clientKeyUntilMs)
    }

    init(
        id: UUID, credentialId: UUID, consumer: String, type: String, tier: WriteTier, expiresAtMs: Int64,
        needsConfirmation: Bool, action: Action, clientKey: String? = nil, clientKeyUntilMs: Int64? = nil
    ) {
        self.clientKey = clientKey
        self.clientKeyUntilMs = clientKeyUntilMs
        self.id = id
        self.credentialId = credentialId
        self.consumer = consumer
        self.type = type
        self.tier = tier
        self.expiresAtMs = expiresAtMs
        self.needsConfirmation = needsConfirmation
        self.action = action
    }
}
