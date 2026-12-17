import Foundation
import Testing
@testable import VitalStreamKit

/// The account a phone syncs for: the one a stored pin of an old pairing names, else the one the pairing names.
struct ManifestGateTests {
    private let store = InMemoryCredentialStore()
    private let deviceId = UUID()
    private let account = UUID()

    private func record(accountId: UUID?) throws -> PairingRecord {
        try TestKeys().pairing(deviceId: deviceId, accountId: accountId)
    }

    private func storePin(user: UUID, device: UUID) throws {
        let pin = ManifestPin(
            userId: user, identityKey: Data(repeating: 1, count: 32), keyEpoch: 1, counter: 1, manifestHash: Data(repeating: 2, count: 32))
        try store.save(try JSONEncoder().encode(StoredManifestPin(deviceId: device, pin: pin)), in: .manifestPin)
    }

    @Test func withoutAPinTheAccountIsTheOneThePairingNames_OrNone() throws {
        let gate = ManifestGate(store: store)
        #expect(try gate.pinnedUserId(for: try record(accountId: account)) == account)
        #expect(try gate.pinnedUserId(for: try record(accountId: nil)) == nil)
    }

    @Test func aStoredPinWinsOverTheAccountOfThePairing() throws {
        let pinned = UUID()
        try storePin(user: pinned, device: deviceId)
        #expect(try ManifestGate(store: store).pinnedUserId(for: try record(accountId: account)) == pinned)
        #expect(try ManifestGate(store: store).pinnedUserId(for: try record(accountId: nil)) == pinned)
    }

    @Test func aPinOfAnotherDeviceIsIgnored() throws {
        try storePin(user: UUID(), device: UUID())
        let gate = ManifestGate(store: store)
        #expect(try gate.pinnedUserId(for: try record(accountId: account)) == account)
        #expect(try gate.pinnedUserId(for: try record(accountId: nil)) == nil)
    }

    @Test func aDamagedPinStopsTheSync_ItNeverLooksLikeNoPin() throws {
        try store.save(Data([1, 2, 3]), in: .manifestPin)
        #expect(throws: SyncStop.storageUnavailable) {
            _ = try ManifestGate(store: store).pinnedUserId(for: try record(accountId: account))
        }
    }
}
