import Foundation

public extension PairingStore {
    /// After the app stopped while a move from server keys waited for the server (a lost reply): confirms the waiting handover
    /// if the server names it as this phone's manifest. True when this phone's slot holds the account's keys.
    func settleUnfinishedMove(record: PairingRecord, slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        guard let userId = try ManifestGate(store: credentials, device: deviceSession).pinnedUserId(for: record) else {
            return false
        }
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try await PhoneMoveSettlement.settle(userId, slots: slots, device: deviceSession, now: Date())
    }

    /// A new recovery kit for the account whose keys this phone holds; nil while it holds none.
    func kitRenewal(record: PairingRecord) throws -> PhoneKitRenewal? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { PhoneKitRenewal(device: deviceSession, userId: $0) }
    }

    /// Handing this phone's key to a new phone; nil while this phone holds no keys.
    func phoneHandoffSender(record: PairingRecord) throws -> PhoneHandoffSender? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { PhoneHandoffSender(device: deviceSession, userId: $0) }
    }

    /// Taking the keys over from the old phone, on the new phone (the account's recovery device).
    func phoneHandoffTakeover(session: PhoneHandoffSession) -> PhoneHandoffTakeover {
        PhoneHandoffTakeover(device: deviceSession, session: session)
    }

    /// The account's passkeys, as the pinned phone sees and removes them, and the account they belong to; nil while this
    /// phone holds no keys.
    func passkeyControl(record: PairingRecord) throws -> (control: PasskeyControl, userId: UUID)? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { (PasskeyControl(device: deviceSession), $0) }
    }

    /// The history re-sync's retirement, while this phone holds the account's keys (its user id from the stored pin).
    func historyControl(record: PairingRecord) throws -> (control: PhoneHistoryControl, userId: UUID)? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { (PhoneHistoryControl(device: deviceSession), $0) }
    }

    /// Turning context data on for the account whose keys this phone holds; nil while it holds none.
    func contextGroupsActivation(record: PairingRecord) throws -> ContextGroupsActivation? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { ContextGroupsActivation(device: deviceSession, userId: $0) }
    }

    /// The re-approval of API keys and webhooks for the account this pairing's pin names; nil before a pin exists.
    func credentialReapproval(record: PairingRecord) throws -> CredentialReapproval? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { CredentialReapproval(device: deviceSession, userId: $0) }
    }
}
