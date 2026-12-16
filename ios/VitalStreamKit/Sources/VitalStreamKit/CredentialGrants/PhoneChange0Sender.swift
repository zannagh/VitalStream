import CryptoKit
import Foundation

/// Sends what the pinned phone signs without changing its keys (a change 0): first whatever waits in the slot, then the
/// new manifest, confirmed once the server took it. A reply that is lost leaves the manifest waiting in the slot, so the
/// next run sends the same bytes again.
struct PhoneChange0Sender: Sendable {
    let device: any DeviceRequesting
    let userId: UUID

    /// Signs `manifest` with `identityKey` on the slot, sends it and confirms it.
    func sign(
        _ manifest: PhoneManifest, identityKey: Curve25519.Signing.PrivateKey, slots: any PhoneManifestSlots, clock: SigningClock
    ) async throws {
        let signed = try PhoneManifestSigner.sign(manifest, identityKey: identityKey, slots: slots, clock: clock)
        try await send([signed])
        try PhoneManifestSigner.confirm(signed, userId: userId, slots: slots, now: clock.now)
    }

    /// What waits in the slot goes first (`PhoneWaitingManifests`, with the seals of keys not listed yet); then the newest
    /// confirmed manifest is what the next one builds on.
    func currentPin(_ slots: any PhoneManifestSlots, slotFolder: URL, now: Date) async throws -> PhoneManifestPin {
        try await currentPin(slots, keyStore: try .secureEnclave(folder: slotFolder), now: now)
    }

    func currentPin(_ slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore, now: Date) async throws -> PhoneManifestPin {
        // A new kit's change of keys is never flushed here: only the server's head decides it.
        let settled = try await PhoneKeyChangeSettlement.settle(userId: userId, slots: slots, keyStore: keyStore, device: device, now: now)
        guard settled != .waiting else {
            throw CredentialReapprovalError.newKitWaiting
        }
        try await PhoneWaitingManifests.flush(userId: userId, device: device, slots: slots, keyStore: keyStore, now: now)
        return try slots.update(userId) { slot in
            guard case .confirmed(let pin) = slot.base, slot.unconfirmed.isEmpty else {
                throw CredentialReapprovalError.notPhoneKeys
            }
            return pin
        }
    }

    private func send(_ manifests: [Data]) async throws {
        let body = try JSONEncoder().encode(["manifests": manifests])
        _ = try await device.send("sync/v1/phone-manifest", method: "POST", body: body)
    }
}
