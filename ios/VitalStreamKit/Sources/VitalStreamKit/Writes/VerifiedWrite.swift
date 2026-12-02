import Foundation

/// An item that passed every check of `WriteVerifier`: what the owner is shown and what is written to HealthKit.
public struct VerifiedWrite: Equatable, Identifiable, Sendable {
    public enum Action: Equatable, Sendable {
        /// Save one sample.
        case create(value: Double, unit: String?, start: Date, end: Date)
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

    /// Whether the owner must pass Face ID or the passcode, not just tap: restricted types and `every`.
    public var needsOwnerAuthentication: Bool {
        needsConfirmation && (tier == .restricted || confirmationEveryTime)
    }

    let confirmationEveryTime: Bool

    init(
        id: UUID, credentialId: UUID, consumer: String, type: String, tier: WriteTier, expiresAtMs: Int64,
        needsConfirmation: Bool, confirmationEveryTime: Bool, action: Action
    ) {
        self.id = id
        self.credentialId = credentialId
        self.consumer = consumer
        self.type = type
        self.tier = tier
        self.expiresAtMs = expiresAtMs
        self.needsConfirmation = needsConfirmation
        self.confirmationEveryTime = confirmationEveryTime
        self.action = action
    }
}
