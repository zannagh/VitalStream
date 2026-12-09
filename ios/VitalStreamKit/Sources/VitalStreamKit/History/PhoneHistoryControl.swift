import CryptoKit
import Foundation
import LocalAuthentication

/// The history re-sync's last step on the pinned phone (docs/phone-keys.md, S3): once this phone has sent its history
/// again under its key epoch, what the server still holds from before is what Health no longer has. The owner is shown how
/// many records that is per group and decides; only then does the phone sign the retirement with its upload key (after
/// Face ID), bound to exactly the count and newest change number it was shown. The server deletes them, restorable on
/// the web for seven days.
public struct PhoneHistoryControl: Sendable {
    static let path = "sync/v1/history"
    private let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    public func status() async throws -> PhoneHistoryStatus {
        try JSONDecoder().decode(PhoneHistoryStatus.self, from: try await device.send(Self.path, method: "GET", body: nil))
    }

    /// Retires `group` as the owner was shown it in `status`; `owner` is an evaluated Face ID context. The number retired.
    public func retire(
        _ group: PhoneHistoryStatus.Group, of status: PhoneHistoryStatus, userId: UUID, slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext
    ) async throws -> Int {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try slots.update(userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base else {
                throw PhoneHistoryError.notCurrent
            }
            return pin
        }
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let upload = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).uploadKey(pin: pin, opener: opener)
        return try await retire(group, keyEpoch: status.keyEpoch, userId: userId, uploadKey: upload, now: Date())
    }

    func retire(
        _ group: PhoneHistoryStatus.Group, keyEpoch: Int64, userId: UUID, uploadKey: Curve25519.Signing.PrivateKey, now: Date,
        retirementId: UUID = UUID()
    ) async throws -> Int {
        let terms = HistoryRetirementTerms(
            retirementId: retirementId, group: group.group, groupEpoch: group.groupEpoch, keyEpoch: keyEpoch,
            count: Int64(group.olderSamples), highWaterSeq: group.highWaterSeq, atMs: Int64((now.timeIntervalSince1970 * 1000).rounded(.down)))
        let body = HistoryRetireRequest(
            retirementId: terms.retirementId, group: terms.group, groupEpoch: terms.groupEpoch, keyEpoch: terms.keyEpoch,
            count: terms.count, highWaterSeq: terms.highWaterSeq, atMs: terms.atMs,
            signature: try HistoryRetireSignature.sign(userId: userId, terms: terms, with: uploadKey))
        do {
            let answer = try await device.send(Self.path + "/retire", method: "POST", body: try JSONEncoder().encode(body))
            return try JSONDecoder().decode(Retired.self, from: answer).retired
        } catch APIError.status(409) {
            // What the owner was shown changed (a record sent again, a new epoch): nothing was deleted; show it again.
            throw PhoneHistoryError.changed
        }
    }

    private struct Retired: Decodable {
        let retired: Int
    }
}

struct HistoryRetireRequest: Encodable {
    let retirementId: UUID
    let group: String
    let groupEpoch: Int64
    let keyEpoch: Int64
    let count: Int64
    let highWaterSeq: Int64
    let atMs: Int64
    let signature: Data
}

public enum PhoneHistoryError: Error, Equatable {
    /// A change of this phone's keys waits for the server's confirmation.
    case notCurrent
    /// What the owner was shown is no longer what the server holds; nothing was deleted.
    case changed
}
