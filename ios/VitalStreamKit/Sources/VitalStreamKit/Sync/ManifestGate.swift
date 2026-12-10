import Foundation

/// Nothing is sealed or uploaded without a manifest that passed here: the first one against the fingerprints pinned at
/// pairing, every later one against the pin of the last accepted one.
public struct ManifestGate: Sendable {
    private let store: any CredentialStore
    private let device: any DeviceRequesting
    private let now: @Sendable () -> Date

    public init(
        store: any CredentialStore,
        device: any DeviceRequesting,
        now: @escaping @Sendable () -> Date = { Date() }
    ) {
        self.store = store
        self.device = device
        self.now = now
    }

    /// Fetches and verifies the manifest and stores its pin.
    public func verified(for record: PairingRecord) async throws -> ManifestCheck {
        let (check, pinned, _) = try await fetch(for: record)
        guard let pin = check.pin else {
            guard let pinned, let pending = check.pendingPin else {
                throw SyncStop.manifestRefused(.brokenChain)
            }
            throw SyncStop.confirmationRequired(KeyChange(
                pinnedFingerprint: try Fingerprint.of(pinned.identityKey, role: .identity),
                newFingerprint: try pending.identityFingerprint()
            ))
        }
        try save(pin, for: record)
        return check
    }

    /// Stores the new pin of a for-cause rotation. Call only after device-owner authentication and "this was me". The
    /// manifest is fetched and verified again, and must still name the key the owner was shown.
    public func confirm(_ change: KeyChange, for record: PairingRecord) async throws {
        let (check, _, _) = try await fetch(for: record)
        guard let pending = check.pendingPin,
              try pending.identityFingerprint() == change.newFingerprint
        else {
            throw SyncStop.manifestNotCurrent
        }
        try save(pending.confirmedByOwner(), for: record)
    }

    /// The server's current manifest as signed, checked as `verified` checks it, with its pin: what a move to phone keys
    /// starts from. A manifest that needs the owner's confirmation first is refused (`manifestNotCurrent`).
    public func current(for record: PairingRecord) async throws -> ServerKeysNow {
        let (check, _, envelope) = try await fetch(for: record)
        guard let pin = check.pin else {
            throw SyncStop.manifestNotCurrent
        }
        try save(pin, for: record)
        return ServerKeysNow(
            signed: envelope.manifest, pin: pin, serverTime: Date(timeIntervalSince1970: Double(envelope.issuedAtMs) / 1000),
            moveAllowed: envelope.phoneMoveAllowed ?? false)
    }

    /// The account the stored pin names, without asking the server: after a move the server serves no manifest. A phone
    /// set up with phone keys pins no server manifest: its account is the one its setup named.
    func pinnedUserId(for record: PairingRecord) throws -> UUID? {
        try storedPin(for: record)?.userId ?? record.accountId
    }

    private func fetch(for record: PairingRecord) async throws -> (ManifestCheck, ManifestPin?, ManifestEnvelope) {
        let data = try await SyncErrors.mappingKeyList {
            try await device.send("sync/v1/manifest", method: "GET", body: nil)
        }
        guard let envelope = try? JSONDecoder().decode(ManifestEnvelope.self, from: data) else {
            throw SyncStop.manifestRefused(.malformed)
        }
        let pinned = try storedPin(for: record)
        do {
            let check = try check(envelope.manifest, against: pinned, record: record)
            try requireCurrent(envelope, check.manifest, record: record)
            return (check, pinned, envelope)
        } catch let refusal as ManifestRefusal {
            throw SyncStop.manifestRefused(refusal)
        }
    }

    private func check(_ signed: Data, against pin: ManifestPin?, record: PairingRecord) throws -> ManifestCheck {
        if let pin {
            return try ManifestVerifier.verify(signed, against: pin, now: now())
        }
        // The phone learns the user id from the first manifest, which the pinned identity key signs.
        let userId = try SignedManifest(parsing: signed).manifest.userId
        return try ManifestVerifier.verifyFirstUse(
            signed,
            userId: userId,
            identityFingerprint: record.identityKeyFingerprint,
            queueSigningFingerprint: record.queueSigningKeyFingerprint,
            now: now()
        )
    }

    private func requireCurrent(_ envelope: ManifestEnvelope, _ manifest: KeyManifest, record: PairingRecord) throws {
        let fingerprint = try Fingerprint.of(manifest.queueSigningKey, role: .queueSigning)
        guard ConstantTime.equals(fingerprint, record.queueSigningKeyFingerprint) else {
            throw SyncStop.queueSigningKeyChanged
        }
        guard SyncFreshness.isValid(
            envelope.freshnessSignature,
            queueSigningKey: manifest.queueSigningKey,
            userId: manifest.userId,
            signedManifest: envelope.manifest,
            issuedAtMs: envelope.issuedAtMs,
            now: now()
        ) else {
            throw SyncStop.manifestNotCurrent
        }
    }

    /// A pin that cannot be read or decoded stops the sync: it must never look like a first use.
    private func storedPin(for record: PairingRecord) throws -> ManifestPin? {
        do {
            guard let data = try store.read(.manifestPin) else {
                return nil
            }
            let stored = try JSONDecoder().decode(StoredManifestPin.self, from: data)
            return stored.deviceId == record.deviceId ? stored.pin : nil
        } catch {
            throw SyncStop.storageUnavailable
        }
    }

    private func save(_ pin: ManifestPin, for record: PairingRecord) throws {
        do {
            let stored = StoredManifestPin(deviceId: record.deviceId, pin: pin)
            try store.save(try JSONEncoder().encode(stored), in: .manifestPin)
        } catch {
            throw SyncStop.storageUnavailable
        }
    }
}
