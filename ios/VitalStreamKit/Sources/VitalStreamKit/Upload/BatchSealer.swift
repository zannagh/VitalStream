import CryptoKit
import Foundation

/// Seals the samples of one group into batches within the server's limits (500 samples, 1 MiB of ciphertext), each
/// under a fresh data key sealed to the group's current key. One key seals at most 500 samples, far below its cap.
struct BatchSealer {
    let manifest: KeyManifest
    let groupKey: ManifestGroupKey
    let sourceSalt: Data

    func seal(_ samples: [HealthSample]) throws -> [UploadBatch] {
        // The server refuses a batch that names a sample twice.
        var seen = Set<UUID>()
        let unique = samples.filter { seen.insert($0.uuid).inserted }
        return try Self.chunks(try unique.compactMap(PreparedSample.make)).map(batch)
    }

    static func chunks(_ samples: [PreparedSample]) -> [[PreparedSample]] {
        var chunks: [[PreparedSample]] = []
        var current: [PreparedSample] = []
        var size = 0
        for sample in samples {
            let full = current.count == UploadBatch.maxSamples
                || size + sample.ciphertextSize > UploadBatch.maxCiphertextBytes
            if full, !current.isEmpty {
                chunks.append(current)
                current = []
                size = 0
            }
            current.append(sample)
            size += sample.ciphertextSize
        }
        return current.isEmpty ? chunks : chunks + [current]
    }

    private func batch(_ samples: [PreparedSample]) throws -> UploadBatch {
        let context = DataKeyContext(
            userId: manifest.userId, group: groupKey.group, groupEpoch: groupKey.groupEpoch)
        let publicKey = try Curve25519.KeyAgreement.PublicKey(rawRepresentation: groupKey.publicKey)
        let (dataKey, sealed) = try DataKeySealer.create(groupKey: publicKey, context: context)
        let uploads = try samples.map { try upload($0, dataKey: dataKey) }
        let wrapped = UploadDataKey(
            hpkeEnc: sealed.encapsulatedKey, wrappedDek: sealed.wrappedKey, commitTag: sealed.commitTag)
        let batchId = UUID()
        return UploadBatch(
            batchId: batchId,
            contentHash: try UploadBatch.hash(
                batchId: batchId, keyEpoch: manifest.keyEpoch, context: context, dataKey: wrapped, samples: uploads),
            keyEpoch: manifest.keyEpoch,
            group: context.group,
            groupEpoch: context.groupEpoch,
            dataKey: wrapped,
            samples: uploads
        )
    }

    private func upload(_ prepared: PreparedSample, dataKey: DataKey) throws -> UploadSample {
        let sample = prepared.sample
        let source = SourceIdentifier.make(bundleId: sample.payload.sourceBundleId ?? "", salt: sourceSalt)
        let aad = SampleAAD(
            userId: manifest.userId, sampleUUID: sample.uuid, type: sample.type,
            startMicros: sample.startMicros, endMicros: sample.endMicros,
            sourceId: source, payloadVersion: SamplePayload.version)
        let sealed = try SamplePayloadCipher.seal(prepared.payload, aad: aad, dataKey: dataKey)
        return UploadSample(
            uuid: sample.uuid, type: sample.type, startUs: sample.startMicros, endUs: sample.endMicros,
            sourceId: source, payloadVersion: SamplePayload.version,
            nonce: Data(sealed.prefix(SamplePayloadCipher.nonceSize)),
            ciphertext: Data(sealed.dropFirst(SamplePayloadCipher.nonceSize)))
    }
}
