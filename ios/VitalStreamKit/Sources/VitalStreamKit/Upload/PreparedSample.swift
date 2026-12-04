import Foundation
import HealthKit

/// A sample with its encoded payload, and the size its ciphertext will have.
struct PreparedSample {
    let sample: HealthSample
    let payload: Data

    var ciphertextSize: Int {
        PayloadPadding.paddedLength(for: payload.count) + SamplePayloadCipher.tagSize
    }

    /// Largest ciphertext the server takes; a canonical field also ends at 65535 bytes.
    static let maxCiphertext = UploadBatch.maxSampleCiphertext - 1

    /// Metadata a sample cannot be written back without.
    static let keptMetadata: Set<String> = [HKMetadataKeyMenstrualCycleStart]

    /// Drops the metadata, except `keptMetadata`, when the payload is too large; nil when it still is.
    static func make(_ sample: HealthSample) throws -> PreparedSample? {
        var payload = sample.payload
        let full = PreparedSample(sample: sample, payload: try payload.encoded())
        if full.ciphertextSize <= maxCiphertext {
            return full
        }
        let kept = payload.metadata?.filter { keptMetadata.contains($0.key) } ?? [:]
        payload.metadata = kept.isEmpty ? nil : kept
        let reduced = PreparedSample(sample: sample, payload: try payload.encoded())
        return reduced.ciphertextSize <= maxCiphertext ? reduced : nil
    }
}
