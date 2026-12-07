import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// After a reset: the old slot is set aside, never dropped, and only with the server's proof and the owner's fresh "yes".
final class SlotResetTests {
    private let folder = SlotFolder()
    private let account = SignerHarness()
    private let nowMs: Int64 = 1_767_225_600_000

    deinit {
        folder.remove()
    }

    @Test func theOldSlotIsSetAsideAndANewOneStarts() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        _ = try store.update(account.user) { slot in
            slot.sent = [Data([1])]
        }
        let before = try Data(contentsOf: store.file(account.user))

        try store.startAgainAfterReset(proof, confirmed: confirmation(), nowMs: nowMs + 1000)

        #expect(try store.update(account.user) { $0 } == PhoneManifestSlot(base: .newAccount))
        let archived = try archives()
        #expect(archived.count == 1)
        #expect(try Data(contentsOf: folder.url.appendingPathComponent(archived[0])) == before)
    }

    /// Also a slot this phone cannot open, or none at all, gives way to a new one.
    @Test func anUnreadableOrMissingSlotStartsAgainToo() throws {
        let store = try folder.store()
        try store.startAgainAfterReset(proof, confirmed: confirmation(), nowMs: nowMs)
        #expect(try archives().isEmpty)
        try store.startAgainAfterReset(proof, confirmed: confirmation(), nowMs: nowMs)
        try folder.store(key: P256.KeyAgreement.PrivateKey()).startAgainAfterReset(proof, confirmed: confirmation(), nowMs: nowMs)
        #expect(try archives().count == 2)
        #expect(throws: PhoneManifestSigningError.slotUnreadable) { try store.update(self.account.user) { $0 } }
    }

    @Test func withoutTheOwnersFreshYesNothingChanges() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        let before = try Data(contentsOf: store.file(account.user))
        let refused: [(OwnerResetConfirmation, Int64)] = [
            (OwnerResetConfirmation(testingOnly: UUID(), confirmedAtMs: nowMs), nowMs),
            (confirmation(), nowMs + OwnerResetConfirmation.windowMs + 1),
            (confirmation(), nowMs - 1),
            (OwnerResetConfirmation(testingOnly: account.user, confirmedAtMs: 0), 0),
        ]
        for (confirmed, at) in refused {
            #expect(throws: PhoneManifestSigningError.resetUnconfirmed) {
                try store.startAgainAfterReset(self.proof, confirmed: confirmed, nowMs: at)
            }
        }
        #expect(try Data(contentsOf: store.file(account.user)) == before)
        #expect(try archives().isEmpty)
    }

    /// A reason that does not name the account gives no confirmation, before the owner is asked at all.
    @MainActor @Test func aReasonThatDoesNotNameTheAccountGivesNothing() async {
        #expect(OwnerResetConfirmation.namesAccount("Reset of vitalstream.test (ada) is confirmed", "vitalstream.test (ada)"))
        #expect(!OwnerResetConfirmation.namesAccount("Reset is confirmed", "vitalstream.test (ada)"))
        #expect(!OwnerResetConfirmation.namesAccount("Reset is confirmed", " "))
        #expect(await OwnerResetConfirmation.afterOwnerAuthentication(
            userId: account.user, accountName: "vitalstream.test (ada)", reason: "Reset is confirmed") == nil)
    }

    private var proof: NoServerManifest {
        NoServerManifest(testingOnly: account.user)
    }

    private func confirmation() -> OwnerResetConfirmation {
        OwnerResetConfirmation(testingOnly: account.user, confirmedAtMs: nowMs)
    }

    private func archives() throws -> [String] {
        try FileManager.default.contentsOfDirectory(atPath: folder.url.path).filter { $0.hasSuffix(".archived") }
    }
}
