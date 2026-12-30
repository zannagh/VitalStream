import CryptoKit
import Foundation
import LocalAuthentication

/// The old phone's side of a move between phones (docs/phone-keys.md, a new phone). After the owner compared the new phone's
/// words and confirmed with Face ID, `send` seals this phone's upload key to the QR code's one-time key and hands it over
/// through the server, signed with that key over the target from the QR code. Nothing else leaves: the new phone opens
/// the other keys with the owner's recovery code. Once the server says this phone is unpaired, `settle` archives its slot
/// and deletes its keys.
public struct PhoneHandoffSender: Sendable {
    static let path = "sync/v1/handoff"
    private let device: any DeviceRequesting
    private let userId: UUID

    public init(device: any DeviceRequesting, userId: UUID) {
        self.device = device
        self.userId = userId
    }

    /// The account whose keys this phone holds, which a scanned code must name.
    public var accountId: UUID {
        userId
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
        return try await send(offer, upload: upload, keyEpoch: pin.keyEpoch, folder: slotFolder, now: Date())
    }

    /// Sends, and notes the handover only after the server clearly took it: keys that perhaps nobody received are never deleted
    /// for it. Without a clear answer it throws `PhoneSendFailure.mayHaveArrived`, and when the note cannot be written, also at
    /// a second try, `PhoneHandoffError.notNoted`; this phone then keeps its keys.
    func send(
        _ offer: PhoneHandoffOffer, upload: Curve25519.Signing.PrivateKey, keyEpoch: Int64, folder: URL, now: Date,
        note: @Sendable (UUID, Int64, URL) throws -> Void = { try PhoneKeyRetirement.markHandedOver($0, keyEpoch: $1, folder: $2) }
    ) async throws -> UUID {
        let handoffId: UUID
        do {
            handoffId = try await send(offer, upload: upload, now: now)
        } catch {
            throw PhoneSendFailure.after(error)
        }
        for _ in 0..<2 where (try? note(userId, keyEpoch, folder)) != nil {
            return handoffId
        }
        guard try PhoneKeyRetirement.covers(userId, in: folder) else {
            throw PhoneHandoffError.notNoted
        }
        // An earlier handover of the same keys is noted already.
        return handoffId
    }

    /// Whether this phone surely keeps its keys when the server signs it out: no handover of them is noted.
    public func keepsKeys(slotFolder: URL) -> Bool {
        (try? PhoneKeyRetirement.covers(userId, in: slotFolder)) == false
    }

    func send(_ offer: PhoneHandoffOffer, upload: Curve25519.Signing.PrivateKey, now: Date) async throws -> UUID {
        guard offer.accountId == userId else {
            throw BrowserReaderOfferError.otherAccount
        }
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

    /// After the handoff: true once the server answered that this phone is unpaired, the only answer that counts (a 404 or
    /// a missing head proves nothing: a rolled-back or hostile server gives those too). Then this phone's slot is archived
    /// and, as it handed its key over itself, its keys are deleted (`PhoneKeyRetirement`). False while it is still paired.
    public func settle(slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try await settle(slots: slots)
    }

    func settle(slots: FilePhoneManifestSlots) async throws -> Bool {
        do {
            _ = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
            return false
        } catch DeviceSessionError.unpaired {
            do {
                try PhoneKeyRetirement.retire(userId, slots: slots)
            } catch {
                throw PhoneKeyRetirement.isDue(userId, in: slots.folder)
                    ? PhoneHandoffError.keysNotDeleted : PhoneHandoffError.keysKept
            }
            // Not noted, or not surely received: nothing was deleted.
            guard !PhoneRootKeyStore.holdsKeys(folder: slots.folder, userId: userId) else {
                throw PhoneHandoffError.keysKept
            }
            return true
        } catch APIError.status(404) {
            return false
        }
    }
}
