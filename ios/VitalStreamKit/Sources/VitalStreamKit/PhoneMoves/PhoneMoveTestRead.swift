import CryptoKit
import Foundation

/// The test read before a move (docs/phone-keys.md): every record the server gave must open with the keys it handed
/// over, its data key with the group key of its epoch and its payload with that data key. Any failure stops the move.
enum PhoneMoveTestRead {
    static func check(_ records: [PhoneMoveTestRecord], keys: KeyHandoffKeys, userId: UUID) throws {
        for record in records {
            guard (try? open(record, keys: keys, userId: userId)) != nil else {
                throw PhoneMoveRefusal.testReadFailed(group: record.group, groupEpoch: record.groupEpoch)
            }
        }
    }

    private static func open(_ record: PhoneMoveTestRecord, keys: KeyHandoffKeys, userId: UUID) throws {
        guard let groupKey = keys.groups.first(where: { $0.group == record.group && $0.groupEpoch == record.groupEpoch })
        else {
            throw VS1Error.authenticationFailed
        }
        let dataKey = try DataKeySealer.open(
            SealedDataKey(encapsulatedKey: record.enc, wrappedKey: record.wrapped, commitTag: record.commitTag),
            groupKey: groupKey.privateKey,
            context: DataKeyContext(userId: userId, group: record.group, groupEpoch: record.groupEpoch))
        let aad = SampleAAD(
            userId: userId, sampleUUID: record.uuid, type: record.type, startMicros: record.startUs, endMicros: record.endUs,
            sourceId: record.sourceId, payloadVersion: record.payloadVersion)
        _ = try SamplePayloadCipher.open(record.nonce + record.ciphertext, aad: aad, dataKey: dataKey)
    }
}
