import CryptoKit
import Foundation

/// The app stopped after a manifest listed the pending grant and before the outbox said so. `retry` finishes it: it asks
/// the owner, then sends that same grant, and signs no second manifest or grant.
public extension BrowserApprovalFlow {
    func hasInterrupted(slotFolder: URL, protectedDataAvailable: Bool) throws -> Bool {
        guard try hasPending(slotFolder: slotFolder) else { return false }
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try isInterrupted(slots: slots, folder: slotFolder)
    }

    internal func isInterrupted(slots: any PhoneManifestSlots, folder: URL) throws -> Bool {
        guard let pending = try outbox(folder).load().pending, !pending.listed else { return false }
        let signed = try JSONDecoder().decode(BrowserApproval.Upload.self, from: pending.body).grant
        let grantId = try BrowserGrantVerifier.parse(signed).0.grantId
        let listing = ManifestGrant(grantId: grantId, hash: Data(SHA256.hash(data: signed)))
        return try slots.update(userId) { slot in
            if case .confirmed(let pin) = slot.base, pin.grants.contains(listing) { return true }
            return try slot.unconfirmed.contains { try SignedPhoneManifest(parsing: $0).manifest.grants.contains(listing) }
        }
    }
}
