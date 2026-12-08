import CryptoKit
import Foundation
import LocalAuthentication

/// The account's passkeys from its pinned phone, which decides about them while it holds the keys (docs/phone-keys.md,
/// passkeys): `list` shows them, `remove` removes one and ends its sessions on the server, signed with the phone's upload
/// key, which Face ID opens. Another device, or an account whose keys are on the server, gets an empty list.
public struct PasskeyControl: Sendable {
    static let path = "sync/v1/passkeys"
    private let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    public func list() async throws -> [PhonePasskey] {
        do {
            return try JSONDecoder().decode([PhonePasskey].self, from: try await device.send(Self.path, method: "GET", body: nil))
        } catch APIError.status(403), APIError.status(404) {
            return []
        }
    }

    /// Removes `id` with a signature of the phone's upload key; `owner` is an evaluated Face ID context that opens it.
    public func remove(_ id: UUID, userId: UUID, slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try slots.update(userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base else {
                throw PasskeyControlError.notThePhone
            }
            return pin
        }
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        let upload = try PhoneRootKeyStore.secureEnclave(folder: slotFolder).uploadKey(pin: pin, opener: opener)
        try await remove(id, userId: userId, uploadKey: upload, now: Date())
    }

    func remove(_ id: UUID, userId: UUID, uploadKey: Curve25519.Signing.PrivateKey, now: Date) async throws {
        let atMs = Int64((now.timeIntervalSince1970 * 1000).rounded(.down))
        let body = PasskeyRemovalRequest(
            atMs: atMs, signature: try PasskeyRemovalSignature.sign(userId: userId, passkeyId: id, atMs: atMs, with: uploadKey))
        do {
            _ = try await device.send(
                "\(Self.path)/\(id.uuidString.lowercased())/removal", method: "POST", body: try JSONEncoder().encode(body))
        } catch DeviceSessionError.conflict, APIError.status(409) {
            throw PasskeyControlError.lastOne
        } catch APIError.status(403) {
            throw PasskeyControlError.notThePhone
        } catch APIError.status(404) {
            throw PasskeyControlError.notFound
        }
    }
}
