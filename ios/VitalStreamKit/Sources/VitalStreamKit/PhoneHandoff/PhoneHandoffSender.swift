import CryptoKit
import Foundation
import LocalAuthentication

/// The old phone's side of a move between phones (docs/phone-keys.md, a new phone). After the owner compared the new phone's
/// words and confirmed with Face ID, `send` seals this phone's upload key to the QR code's one-time key and hands it over
/// through the server, signed with that key over the target from the QR code. Nothing else leaves: the new phone opens
/// the other keys with the owner's recovery code. Once the new phone took over, `settle` archives this phone's slot.
public struct PhoneHandoffSender: Sendable {
    static let path = "sync/v1/handoff"
    private let device: any DeviceRequesting
    private let userId: UUID

    public init(device: any DeviceRequesting, userId: UUID) {
        self.device = device
        self.userId = userId
    }

    /// `owner` is an evaluated Face ID context that opens the upload key. Returns the handoff's id.
    @discardableResult
    public func send(_ offer: PhoneHandoffOffer, slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext) async throws -> UUID {
        guard offer.accountId == userId else {
            throw BrowserReaderOfferError.otherAccount
        }
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try slots.update(userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base, slot.unconfirmed.isEmpty else {
                throw PhoneManifestSigningError.noSlot
            }
            return pin
        }
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let upload = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).uploadKey(pin: pin, opener: opener)
        return try await send(offer, upload: upload, now: Date())
    }

    func send(_ offer: PhoneHandoffOffer, upload: Curve25519.Signing.PrivateKey, now: Date) async throws -> UUID {
        let handoffId = UUID()
        let recipient = try Curve25519.KeyAgreement.PublicKey(rawRepresentation: offer.oneTimeKey)
        let sealed = try VS1HPKE.seal(upload.rawRepresentation, to: recipient, info: try offer.sealInfo(handoffId: handoffId))
        let atMs = Int64((now.timeIntervalSince1970 * 1000).rounded(.down))
        let message = try PhoneHandoffSignature.message(
            userId: userId, handoffId: handoffId, toDeviceId: offer.deviceId, toUploadKey: offer.uploadKey,
            enc: sealed.encapsulatedKey, ciphertext: sealed.ciphertext, atMs: atMs)
        let body = PhoneHandoffUpload(
            handoffId: handoffId, toDeviceId: offer.deviceId, toUploadKey: offer.uploadKey, enc: sealed.encapsulatedKey,
            ciphertext: sealed.ciphertext, atMs: atMs, signature: try upload.signature(for: message))
        _ = try await device.send(Self.path, method: "POST", body: try JSONEncoder().encode(body))
        return handoffId
    }

    /// After the handoff: true once the keys moved (this phone was unpaired, or the server names another phone's manifest),
    /// and this phone's slot was archived (kept, never read again). False while this phone is still the phone.
    public func settle(slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        try await settle(slots: try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable))
    }

    func settle(slots: FilePhoneManifestSlots) async throws -> Bool {
        do {
            _ = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
            return false
        } catch DeviceSessionError.unpaired, APIError.status(404) {
            try slots.archive(userId, nowMs: Int64(Date().timeIntervalSince1970 * 1000))
            return true
        }
    }
}
