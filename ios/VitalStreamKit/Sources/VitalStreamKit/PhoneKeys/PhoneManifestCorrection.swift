import Foundation

/// A verified time correction. The owner must see all of it and agree before the pending pin is released.
public struct PhoneManifestCorrection: Sendable {
    /// Time of the last manifest before the future ones; nil when this device never saw it.
    public let lastGoodAtMs: Int64?
    /// Times of future manifests this device had already accepted.
    public let pinnedFutureMs: [Int64]
    /// Every manifest of the run, the correction last.
    public let steps: [CorrectionStep]
    /// Releases the pin to store once the owner agreed.
    public let pendingPin: PendingPhoneManifestPin
}
