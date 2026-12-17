import CryptoKit
import Foundation

/// Settles what a phone that was moved from server keys left behind: a slot based on the server's last manifest with its
/// handover waiting (the move's reply was lost, or the app stopped). The server still names the account's head at
/// `GET sync/v1/phone-move/head`; when that is the waiting handover, the move took effect and the handover is confirmed.
enum PhoneMoveSettlement {
    /// True when this phone's slot holds the account's keys: confirmed now, or before.
    static func settle(_ userId: UUID, slots: any PhoneManifestSlots, device: any DeviceRequesting, now: Date) async throws -> Bool {
        let waiting: Data?
        do {
            let (confirmed, last) = try slots.update(userId) { slot -> (Bool, Data?) in
                switch slot.base {
                case .confirmed: (true, nil)
                case .serverKeys: (false, slot.unconfirmed.last)
                case .newAccount: (false, nil)
                }
            }
            if confirmed {
                return true
            }
            waiting = last
        } catch PhoneManifestSigningError.noSlot {
            return false
        }
        guard let waiting,
              try SignedPhoneManifest(parsing: waiting).manifest.change == .handover,
              try await isServerHead(waiting, device: device)
        else {
            return false
        }
        try PhoneManifestSigner.confirm(waiting, userId: userId, slots: slots, now: now)
        return true
    }

    /// Whether the server names `signed` as the account's newest manifest for this phone. 404: not (yet).
    private static func isServerHead(_ signed: Data, device: any DeviceRequesting) async throws -> Bool {
        let data: Data
        do {
            data = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        } catch APIError.status(404) {
            return false
        }
        let head = try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data)
        return head.hash.map { ConstantTime.equals($0, Data(SHA256.hash(data: signed))) } ?? false
    }
}
