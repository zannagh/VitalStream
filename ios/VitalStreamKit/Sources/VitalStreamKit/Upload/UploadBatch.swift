import CryptoKit
import Foundation

/// The body of `POST /sync/v1/batches`: samples of one group under one data key.
public struct UploadBatch: Equatable, Sendable, Codable {
    public static let maxSamples = 500
    public static let maxCiphertextBytes = 1024 * 1024
    public static let maxSampleCiphertext = 64 * 1024

    public let batchId: UUID
    public let contentHash: Data
    public let keyEpoch: Int64
    public let group: String
    public let groupEpoch: Int64
    public let dataKey: UploadDataKey
    public let samples: [UploadSample]

    /// The server's `BatchContentHash`: `SHA-256(canon("VS1", "batch", …) ‖ canon(sample) ‖ …)`.
    static func hash(
        batchId: UUID,
        keyEpoch: Int64,
        context: DataKeyContext,
        dataKey: UploadDataKey,
        samples: [UploadSample]
    ) throws -> Data {
        var hasher = SHA256()
        hasher.update(data: try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.batchLabel)
            try writer.add(batchId)
            try writer.add(keyEpoch)
            try writer.addASCII(context.group)
            try writer.add(context.groupEpoch)
            try writer.add(dataKey.hpkeEnc)
            try writer.add(dataKey.wrappedDek)
            try writer.add(dataKey.commitTag)
        })
        for sample in samples {
            hasher.update(data: try encode(sample))
        }
        return Data(hasher.finalize())
    }

    private static func encode(_ sample: UploadSample) throws -> Data {
        // A ciphertext may be longer than one canonical field; the server refuses such a sample the same way.
        try CanonWriter.encode { writer in
            try writer.add(sample.uuid)
            try writer.addASCII(sample.type)
            try writer.add(sample.startUs)
            try writer.add(sample.endUs)
            try writer.add(sample.sourceId)
            try writer.add(Int64(sample.payloadVersion))
            try writer.add(sample.nonce)
            try writer.add(sample.ciphertext)
        }
    }
}
