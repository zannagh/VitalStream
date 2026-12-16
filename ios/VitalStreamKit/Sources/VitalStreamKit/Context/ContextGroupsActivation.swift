import Foundation
import LocalAuthentication

/// Turns context data on for an account whose keys this phone holds (docs/context-data.md, docs/phone-keys.md "Adding a
/// group"): the location and device group keys are made, kept in the key file under RK like every other group key, their
/// seals sent to the server first (`POST /sync/v1/phone-manifest/seals`), and then a change 0 that lists them is signed
/// and sent. The server takes no newly listed group without its seal, so a recovery, a new phone and the next kit always
/// find the key. Every later manifest copies the listed groups, so they stay on. There is no "off" here: listing fewer
/// groups would end every reader and webhook grant that names them, so turning recording off on the phone stops recording
/// only.
public struct ContextGroupsActivation: Sendable {
    private let device: any DeviceRequesting
    private let userId: UUID

    public init(device: any DeviceRequesting, userId: UUID) {
        self.device = device
        self.userId = userId
    }

    /// Turns it on; `owner` is an evaluated Face ID context. Nothing is signed when the newest manifest lists both groups
    /// already. The first manifest of a run may ask for the date: it throws `askOwner(question)`; on a yes call again with
    /// the answer.
    public func turnOn(
        slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let store = try PhoneRootKeyStore.secureEnclave(folder: slotFolder)
        let pin = try await PhoneChange0Sender(device: device, userId: userId).currentPin(slots, keyStore: store, now: Date())
        try await turnOn(
            pin: pin, store: store, opener: try PhoneRootKeyStore.opener(folder: slotFolder, context: owner),
            slots: slots, clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    /// Whether this phone holds the account's keys, so that only it can turn context data on.
    public func holdsKeys(slotFolder: URL) -> Bool {
        PhoneRootKeyStore.holdsKeys(folder: slotFolder, userId: userId)
    }

    /// Before what waits in the slot goes again (`PhoneWaitingManifests`, by every flow): the seals of keys made for
    /// groups the confirmed manifest does not list yet. A change 0 that lists them and that the server refused for want of
    /// them (a lost seal row, say) then goes through. A clear refusal of the seals (the server lists the groups already,
    /// after a lost reply) is left to the manifest's own answer.
    func resendSeals(slots: any PhoneManifestSlots, store: PhoneRootKeyStore) async throws {
        let base = try slots.update(userId) { slot -> PhoneManifestPin? in
            guard case .confirmed(let pin) = slot.base else { return nil }
            return pin
        }
        guard let base else {
            return
        }
        let seals = try store.unlistedGroupSeals(pin: base, groups: Self.missing(base))
        guard !seals.isEmpty else {
            return
        }
        do {
            try await sendSeals(seals)
        } catch DeviceSessionError.conflict {
            return
        } catch let error as APIError where PhoneWaitingManifests.refusedForSure(error) {
            return
        }
    }

    func turnOn(
        pin: PhoneManifestPin, store: PhoneRootKeyStore, opener: PhoneSlotSealer, slots: any PhoneManifestSlots, clock: SigningClock
    ) async throws {
        let missing = Self.missing(pin)
        guard !missing.isEmpty else {
            return
        }
        // The keys are on the phone before the server sees a seal, and sealed on the server before a manifest lists them.
        let seals = try store.addGroupKeys(pin: pin, opener: opener, groups: missing)
        try await sendSeals(seals)
        let identity = try store.heldKeys(pin: pin, opener: opener, groups: []).identityKey()
        let added = seals.map { ManifestGroupKey(group: $0.target, groupEpoch: $0.groupEpoch, publicKey: $0.publicKey) }
        try await PhoneChange0Sender(device: device, userId: userId)
            .sign(Self.next(after: pin, adding: added), identityKey: identity, slots: slots, clock: clock)
    }

    /// The change 0 after `pin`: the same keys, phone and grants, with `adding` listed beside its groups (by name's bytes).
    static func next(after pin: PhoneManifestPin, adding: [ManifestGroupKey]) -> PhoneManifest {
        let groups = (pin.listed + adding).sorted { $0.group.utf8.lexicographicallyPrecedes($1.group.utf8) }
        return PhoneManifest(
            userId: pin.userId, keyEpoch: pin.keyEpoch, counter: pin.counter + 1, signedAtMs: pin.signedAtMs,
            previousHash: pin.manifestHash, change: .none, identityKey: pin.identityKey, signingPhoneId: pin.phone.phoneId,
            phones: [pin.phone], groups: groups, grants: pin.grants)
    }

    private func sendSeals(_ seals: [PhoneMoveSeal]) async throws {
        _ = try await device.send("sync/v1/phone-manifest/seals", method: "POST", body: try JSONEncoder().encode(["seals": seals]))
    }

    private static func missing(_ pin: PhoneManifestPin) -> [String] {
        SyncEngine.contextGroups.filter { group in !pin.listed.contains { $0.group == group } }
    }
}
