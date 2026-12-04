import Foundation

/// Writes to HealthKit. The app has the real one; it asks for write permission for the one type in front of it, only
/// after the owner confirmed an item that needs it, and checks a delete's target before removing anything.
public protocol WriteApplying: Sendable {
    /// Saves the sample (metadata: `HKMetadataKeySyncIdentifier` = the write id, `SyncVersion` 1,
    /// `VitalStreamConsumer`, `VitalStreamCredential`, for menstrual flow `HKMetadataKeyMenstrualCycleStart`) or deletes the target; returns the sample's uuid.
    /// `wasApplied` says whether this app applied a given write id. Throws a `WriteRejection`.
    func apply(_ write: VerifiedWrite, wasApplied: @Sendable (UUID) -> Bool) async throws -> UUID
}

/// Tells the owner a write waits for them, while the app is not open.
public protocol WriteNotifying: Sendable {
    /// Must not say what the value is: a notification shows on a locked screen.
    func writesWaiting(count: Int) async
}
