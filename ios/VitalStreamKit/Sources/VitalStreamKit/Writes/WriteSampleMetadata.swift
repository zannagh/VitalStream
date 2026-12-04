import Foundation
import HealthKit

/// The metadata of a sample this app writes to HealthKit.
public enum WriteSampleMetadata {
    public static let consumerKey = "VitalStreamConsumer"
    public static let credentialKey = "VitalStreamCredential"

    /// The write id as the sync identifier, who asked, and for menstrual flow whether the sample begins a cycle
    /// (HealthKit refuses to save one without that).
    public static func make(for write: VerifiedWrite, cycleStart: Bool?) -> [String: Any] {
        var metadata: [String: Any] = [
            HKMetadataKeySyncIdentifier: write.id.uuidString,
            HKMetadataKeySyncVersion: 1,
            consumerKey: write.consumer,
            credentialKey: write.credentialId.uuidString,
        ]
        if let cycleStart {
            metadata[HKMetadataKeyMenstrualCycleStart] = cycleStart
        }
        return metadata
    }
}
