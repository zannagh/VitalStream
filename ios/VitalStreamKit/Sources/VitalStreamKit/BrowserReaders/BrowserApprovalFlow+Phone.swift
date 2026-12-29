import Foundation
import LocalAuthentication

public extension PairingStore {
    func browserApproval(record: PairingRecord) throws -> BrowserApprovalFlow? {
        try ManifestGate(store: credentials).pinnedUserId(for: record).map {
            BrowserApprovalFlow(
                device: BrowserApprovalDevice(session: deviceSession, record: record), userId: $0, serverOrigin: record.server.origin)
        }
    }

    /// The eight words of the account's identity key as this phone's own manifest pin names it (role `phone-ik`, as the
    /// recovery kit and the browser show them); nil without a pin.
    func phoneIdentityWords(record: PairingRecord, slotFolder: URL, protectedDataAvailable: Bool) throws -> [String]? {
        guard let userId = try ManifestGate(store: credentials).pinnedUserId(for: record),
              PhoneRootKeyStore.holdsKeys(folder: slotFolder, userId: userId) else { return nil }
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try PinnedIdentityWords.words(userId: userId, slots: slots)
    }
}

public extension BrowserApprovalFlow {
    func proposal(_ text: String, slotFolder: URL, protectedDataAvailable: Bool) async throws -> BrowserApprovalProposal {
        guard holdsKeys(slotFolder: slotFolder) else { throw BrowserApprovalFlowError.noKeys }
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try await proposal(text, slots: slots, now: .now)
    }

    @MainActor func approve(
        _ proposal: BrowserApprovalProposal, choice: BrowserApprovalChoice, expiresAt: Date, slotFolder: URL,
        protectedDataAvailable: Bool, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let owner = BrowserApprovalOwner()
        defer { owner.context.invalidate() }
        let phone = try phone(slotFolder, protectedDataAvailable, owner, timeConfirmation)
        try await approve(proposal, choice: choice, expiresAt: expiresAt, phone: phone)
    }

    @MainActor func retry(
        slotFolder: URL, protectedDataAvailable: Bool, requestId: UUID? = nil, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let owner = BrowserApprovalOwner()
        defer { owner.context.invalidate() }
        try await retry(phone: phone(slotFolder, protectedDataAvailable, owner, timeConfirmation), requestId: requestId)
    }

    @MainActor func stop(_ id: UUID, slotFolder: URL, protectedDataAvailable: Bool, timeConfirmation: OwnerTimeConfirmation? = nil) async throws {
        let owner = BrowserApprovalOwner()
        defer { owner.context.invalidate() }
        try await stop(id, phone: phone(slotFolder, protectedDataAvailable, owner, timeConfirmation))
    }

    private func phone(
        _ folder: URL, _ protectedDataAvailable: Bool, _ owner: BrowserApprovalOwner, _ confirmation: OwnerTimeConfirmation?
    ) throws -> Phone {
        guard holdsKeys(slotFolder: folder) else { throw BrowserApprovalFlowError.noKeys }
        return Phone(
            slots: try FilePhoneManifestSlots.onThisPhone(folder: folder, protectedDataAvailable: protectedDataAvailable),
            store: try PhoneRootKeyStore.secureEnclave(folder: folder), owner: owner,
            opener: { try PhoneRootKeyStore.opener(folder: folder, context: owner.context) }, confirmation: confirmation)
    }
}

private struct BrowserApprovalDevice: DeviceRequesting {
    let session: DeviceSession
    let record: PairingRecord

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        try await send(path, method: method, body: body, atItsTurn: {})
    }

    func send(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        try await session.send(DeviceRequest(path: path, method: method, body: body, pairing: record), atItsTurn: atItsTurn)
    }

    func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        try await sendReadingRefusal(path, method: method, body: body, atItsTurn: {})
    }

    func sendReadingRefusal(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        let request = DeviceRequest(path: path, method: method, body: body, readsRefusal: true, pairing: record)
        return try await session.send(request, atItsTurn: atItsTurn)
    }
}

@MainActor
private final class BrowserApprovalOwner: OwnerAuthenticating {
    let context = LAContext()

    func authenticate(reason: String) async -> Bool {
        (try? await context.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason)) == true
    }
}
