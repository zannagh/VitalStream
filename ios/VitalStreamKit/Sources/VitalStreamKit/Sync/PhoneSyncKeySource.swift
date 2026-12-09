import Foundation

/// The keys a sync uses when this phone holds the account's keys (docs/phone-keys.md, "Sync under phone keys"): the
/// newest manifest the server confirmed, from this phone's own slot. Its listed group keys, key epoch and account are what
/// batches are sealed under and checked against, and its grants are what writes are checked with. Only the queue-signing
/// key comes from the server (`GET /sync/v1/phone-manifest`), and only when it is the one pinned at pairing. A phone
/// without a slot for the account uses the server's manifest as before; no Secure Enclave key is made to find that out.
public struct PhoneSyncKeySource: Sendable {
    private let folder: URL
    private let slots: @Sendable () async throws -> any PhoneManifestSlots

    /// `protectedDataAvailable` is read on the main actor, where UIKit answers it.
    public init(folder: URL, protectedDataAvailable: @escaping @MainActor @Sendable () -> Bool) {
        self.init(folder: folder) {
            try FilePhoneManifestSlots.onThisPhone(folder: folder, protectedDataAvailable: await protectedDataAvailable())
        }
    }

    /// With another slot store (tests).
    init(folder: URL, slots: @escaping @Sendable () async throws -> any PhoneManifestSlots) {
        self.folder = folder
        self.slots = slots
    }

    /// Nil when this phone holds no slot for the account.
    func load(userId: UUID, record: PairingRecord, device: any DeviceRequesting) async throws -> SyncKeys? {
        let slotFile = folder.appendingPathComponent("\(userId.uuidString.lowercased()).slot")
        guard FileManager.default.fileExists(atPath: slotFile.path) else {
            return nil
        }
        let pin = try await confirmedPin(userId)
        // Only the phone the manifest pins uploads (the server checks the same).
        guard pin.userId == userId, pin.phone.phoneId == record.deviceId else {
            throw SyncStop.notAllowed
        }
        let manifest = KeyManifest(
            userId: pin.userId, keyEpoch: pin.keyEpoch, counter: pin.counter, identityKey: pin.identityKey,
            queueSigningKey: try await queueSigningKey(record: record, device: device), groups: pin.listed)
        return SyncKeys(manifest: manifest, phoneGrants: PhoneWriteTrust(pin: pin))
    }

    private func confirmedPin(_ userId: UUID) async throws -> PhoneManifestPin {
        do {
            return try await slots().update(userId) { slot in
                // A change waiting for the server's confirmation: the server's head is still the base, so wait for it.
                guard case .confirmed(let pin) = slot.base else {
                    throw SyncStop.manifestNotCurrent
                }
                return pin
            }
        } catch let stop as SyncStop {
            throw stop
        } catch {
            throw SyncStop.storageUnavailable
        }
    }

    private struct View: Decodable {
        let queueSigningKey: Data
    }

    private func queueSigningKey(record: PairingRecord, device: any DeviceRequesting) async throws -> Data {
        let data = try await SyncErrors.mapping {
            try await device.send("sync/v1/phone-manifest", method: "GET", body: nil)
        }
        guard let view = try? JSONDecoder().decode(View.self, from: data) else {
            throw SyncStop.manifestRefused(.malformed)
        }
        let fingerprint = try Fingerprint.of(view.queueSigningKey, role: .queueSigning)
        guard ConstantTime.equals(fingerprint, record.queueSigningKeyFingerprint) else {
            throw SyncStop.queueSigningKeyChanged
        }
        return view.queueSigningKey
    }
}
