import Foundation

/// A verified time correction. The owner must see all of it and agree before the pending pin is released.
public struct PhoneManifestCorrection: Sendable {
    /// Time of the last manifest before the future ones; nil when this device never saw it.
    public let lastGoodAtMs: Int64?
    /// Every future-dated manifest, also those this device had already accepted, then the correction. A device with a
    /// correct clock is shown the same.
    public let steps: [ManifestStep]
    /// Releases the pin to store once the owner agreed.
    public let pendingPin: PendingPhoneManifestPin
}
