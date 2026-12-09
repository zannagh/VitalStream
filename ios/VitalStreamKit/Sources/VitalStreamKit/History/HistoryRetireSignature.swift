import CryptoKit
import Foundation

/// The pinned phone's word that it sent a group's history again under the group's current epoch (docs/phone-keys.md, S3):
/// an Ed25519 signature with its upload key over `canon("VS1", "history-retire", 3, account, retirement, group,
/// group_epoch, key_epoch, count, high_water_seq, atMs)` (vector `vs1/history-retire.json`). It binds exactly what the
/// phone saw; the server retires only while that still holds, and takes each retirement id once.
enum HistoryRetireSignature {
    static let version: Int64 = 3

    static func message(userId: UUID, terms: HistoryRetirementTerms) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.historyRetireLabel)
            try writer.add(version)
            try writer.add(userId)
            try writer.add(terms.retirementId)
            try writer.addASCII(terms.group)
            try writer.add(terms.groupEpoch)
            try writer.add(terms.keyEpoch)
            try writer.add(terms.count)
            try writer.add(terms.highWaterSeq)
            try writer.add(terms.atMs)
        }
    }

    static func sign(userId: UUID, terms: HistoryRetirementTerms, with key: Curve25519.Signing.PrivateKey) throws -> Data {
        try key.signature(for: message(userId: userId, terms: terms))
    }
}
