import Foundation

/// A sample with its encoded payload, and the size its ciphertext will have.
struct PreparedSample {
    let sample: HealthSample
    let payload: Data

    var ciphertextSize: Int {
        PayloadPadding.paddedLength(for: payload.count) + SamplePayloadCipher.tagSize
    }

    /// Largest ciphertext the server takes; a canonical field also ends at 65535 bytes.
    static let maxCiphertext = UploadBatch.maxSampleCiphertext - 1

    /// Drops the metadata when the payload is too large; nil when it still is.
    static func make(_ sample: HealthSample) throws -> PreparedSample? {
        var payload = sample.payload
        let full = PreparedSample(sample: sample, payload: try payload.encoded())
        if full.ciphertextSize <= maxCiphertext {
            return full
        }
        payload.metadata = nil
        let reduced = PreparedSample(sample: sample, payload: try payload.encoded())
        return reduced.ciphertextSize <= maxCiphertext ? reduced : nil
    }
}
