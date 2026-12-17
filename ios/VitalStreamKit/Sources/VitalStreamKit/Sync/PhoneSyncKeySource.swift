import Foundation

/// The keys a sync uses when this phone holds the account's keys (docs/phone-keys.md, "Sync under phone keys"): the
/// newest manifest the server confirmed, from this phone's own slot. Its listed group keys, key epoch and account are what
/// batches are sealed under and checked against, and its grants are what writes are checked with. Only the queue-signing
/// key comes from the server (`GET /sync/v1/phone-manifest`), and only when it is the one pinned at pairing. A phone
/// without a slot for the account holds no keys (`load` answers nil, the sync stops with `SyncStop.noPhoneKeys`); no
/// Secure Enclave key is made to find that out.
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
        // A move from server keys whose reply was lost: the server's head may name its waiting handover.
        _ = try? await PhoneMoveSettlement.settle(userId, slots: try await slots(), device: device, now: Date())
        let pin = try await confirmedPin(userId)
        // Only the phone the manifest pins uploads (the server checks the same).
        guard pin.userId == userId, pin.phone.phoneId == record.deviceId else {
            throw SyncStop.notAllowed
        }
        let manifest = KeyManifest(
            userId: pin.userId, keyEpoch: pin.keyEpoch, counter: pin.counter, identityKey: pin.identityKey,
            queueSigningKey: try await queueSigningKey(userId: userId, record: record, device: device), groups: pin.listed)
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
        let manifest: Data?
        let queueSigningKey: Data
    }

    // Every request carries a fresh challenge (32 random bytes, base64url without padding), which the server's signed
    // "no manifest" answer signs; without one the server answers 400.
    private func queueSigningKey(userId: UUID, record: PairingRecord, device: any DeviceRequesting) async throws -> Data {
        let challenge = NoServerManifest.challenge()
        let path = "sync/v1/phone-manifest?challenge=" + Base64URL.encode(challenge)
        let data = try await SyncErrors.mappingKeyList {
            try await device.send(path, method: "GET", body: nil)
        }
        guard let view = try? JSONDecoder().decode(View.self, from: data) else {
            throw SyncStop.manifestRefused(.malformed)
        }
        guard view.manifest != nil else {
            // The server says it holds no manifest, though this phone holds a confirmed one: only its signed statement for
            // this account and this challenge counts, checked as for a new account.
            guard (try? NoServerManifest(answer: data, challenge: challenge, userId: userId, pairing: record, now: Date())) != nil else {
                throw SyncStop.manifestRefused(.badSignature)
            }
            throw SyncStop.serverHasNoKeyList
        }
        let fingerprint = try Fingerprint.of(view.queueSigningKey, role: .queueSigning)
        guard ConstantTime.equals(fingerprint, record.queueSigningKeyFingerprint) else {
            throw SyncStop.queueSigningKeyChanged
        }
        return view.queueSigningKey
    }
}
