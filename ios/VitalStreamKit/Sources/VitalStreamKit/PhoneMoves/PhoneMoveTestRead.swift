import CryptoKit
import Foundation

/// The test read before a move (docs/phone-keys.md): for every group and epoch the server lists as holding data, one of its
/// records must open with the keys handed over, its data key with the group key of that epoch and its payload with that data
/// key. A record of an epoch not listed, an epoch listed twice, or an epoch none of whose records opens stops the move, so
/// no history seal goes unchecked.
enum PhoneMoveTestRead {
    static func check(_ answer: PhoneMoveTestAnswer, keys: KeyHandoffKeys, userId: UUID) throws {
        let listed = Set(answer.epochs)
        let stray = answer.records.first { !listed.contains(PhoneMoveTestEpoch(group: $0.group, groupEpoch: $0.groupEpoch)) }
        if let stray {
            throw PhoneMoveRefusal.testReadFailed(group: stray.group, groupEpoch: stray.groupEpoch)
        }
        if let twice = Dictionary(grouping: answer.epochs, by: { $0 }).first(where: { $0.value.count > 1 })?.key {
            throw PhoneMoveRefusal.testReadFailed(group: twice.group, groupEpoch: twice.groupEpoch)
        }
        for epoch in answer.epochs {
            let opened = answer.records
                .filter { $0.group == epoch.group && $0.groupEpoch == epoch.groupEpoch }
                .contains { (try? open($0, keys: keys, userId: userId)) != nil }
            guard opened else {
                throw PhoneMoveRefusal.testReadFailed(group: epoch.group, groupEpoch: epoch.groupEpoch)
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
