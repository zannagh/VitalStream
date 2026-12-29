import Foundation
import Testing
@testable import VitalStreamKit

/// What a person sees when an approval cannot go on, and how a kept one is finished or discarded.
@MainActor
struct BrowserApprovalRecoveryTests {
    nonisolated private static let reasons = [
        "too_many", "unknown_request", "other_request", "key_epoch", "group_epoch", "not_listed", "no_manifest", "wraps",
        "id_taken", "answered", "stopped", "clock_ahead", "expired", "bad_lifetime", "bad_signature", "other_account",
        "malformed", "unknown_version",
    ]

    @Test(arguments: reasons)
    func theServersRefusalReasonReachesThePerson(_ reason: String) async throws {
        let kit = try await BrowserFlowFixture()
        kit.transport.reply.withLock { $0 = .refused(reason) }
        let refusal = BrowserGrantUploadRefused(reason: reason)
        await #expect(throws: refusal) { try await kit.approve() }
        #expect(try !kit.hasPending())
        #expect(BrowserApprovalFailureText.text(for: refusal) == refusal.message)
        #expect(refusal.message != BrowserGrantUploadRefused(reason: "something_new").message)
    }

    @Test func tooManyBrowsersSaysToStopAnOldOne() {
        let text = BrowserApprovalFailureText.text(for: BrowserGrantUploadRefused(reason: "too_many"))
        #expect(text.contains("most approved browsers"))
        #expect(text.contains("Stop an old browser in the list"))
    }

    @Test func anExpiredRequestHintsAtTheClock() {
        let errors: [any Error] = [BrowserRequestMismatch.notPending, BrowserGrantUploadRefused(reason: "unknown_request")]
        for error in errors {
            #expect(BrowserApprovalFailureText.text(for: error).contains("check this iPhone’s date and time"))
        }
    }

    @Test(arguments: [true, false])
    func aPendingApprovalFromBeforeAResetIsDiscarded(_ listed: Bool) async throws {
        let before = try await BrowserFlowFixture()
        if listed {
            before.transport.reply.withLock { $0 = .unreachable }
            before.transport.listUnavailable.withLock { $0 = true }
        } else {
            before.transport.server.loseNextManifestReply.withLock { $0 = true }
        }
        await #expect(throws: (any Error).self) { try await before.approve() }
        let saved = try #require(try outbox(before).load().pending)
        #expect(saved.listed == listed)
        // The same account set up again on this phone: a new identity key, the old outbox still there.
        let after = try await BrowserFlowFixture()
        let target = outbox(after)
        let begun = try target.begin(saved.requestId) { saved.body }
        try target.replace(begun, with: saved)
        await #expect(throws: BrowserApprovalFlowError.newCode) { try await after.flow.retry(phone: after.phone) }
        #expect(try !after.hasPending())
        #expect(after.transport.uploads.withLock { $0 }.isEmpty)
        #expect(after.transport.server.manifestUploads.withLock { $0 }.isEmpty)
    }

    @Test func anApprovalStoppedAfterItsManifestIsFinishedWithoutASecondOne() async throws {
        let kit = try await BrowserFlowFixture()
        #expect(try !kit.flow.isInterrupted(slots: kit.phone.slots, folder: kit.phone.store.folder))
        kit.transport.reply.withLock { $0 = .unreachable }
        kit.transport.listUnavailable.withLock { $0 = true }
        await #expect(throws: BrowserApprovalFlowError.unconfirmed) { try await kit.approve() }
        // The app dies before the outbox records that the manifest lists the grant.
        let listed = try #require(try outbox(kit).load().pending)
        var unmarked = listed
        unmarked.listed = false
        try outbox(kit).replace(listed, with: unmarked)
        #expect(try kit.flow.isInterrupted(slots: kit.phone.slots, folder: kit.phone.store.folder))
        kit.transport.reply.withLock { $0 = .accept }
        kit.transport.listUnavailable.withLock { $0 = false }
        kit.owner.allows = false
        await #expect(throws: BrowserApprovalNotAuthenticated()) { try await kit.flow.retry(phone: kit.phone) }
        #expect(kit.transport.uploads.withLock { $0 }.isEmpty)
        kit.owner.allows = true
        try await kit.retry()
        #expect(kit.transport.server.manifestUploads.withLock { $0 }.count == 1)
        #expect(kit.transport.uploads.withLock { $0 } == [listed.body])
        #expect(try kit.pin().counter == 2)
        #expect(try !kit.hasPending())
    }

    @Test func aManifestWhoseReplyWasLostCountsAsInterrupted() async throws {
        let kit = try await BrowserFlowFixture()
        kit.transport.server.loseNextManifestReply.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await kit.approve() }
        #expect(try kit.flow.isInterrupted(slots: kit.phone.slots, folder: kit.phone.store.folder))
    }

    @Test func theIdentityWordsComeFromThePhonesPinAndNeedOne() async throws {
        let kit = try await BrowserFlowFixture()
        let pin = try kit.pin()
        let expected = try FingerprintWords.words(for: Fingerprint.of(pin.identityKey, role: .phoneIdentity))
        #expect(try PinnedIdentityWords.words(userId: pin.userId, slots: kit.phone.slots) == expected)
        #expect(expected.count == 8)
        let unpinned = FakeManifestSlots([pin.userId: PhoneManifestSlot(base: .newAccount)])
        #expect(try PinnedIdentityWords.words(userId: pin.userId, slots: unpinned) == nil)
    }

    private func outbox(_ kit: BrowserFlowFixture) -> BrowserApprovalOutbox {
        BrowserApprovalOutbox(folder: kit.phone.store.folder, userId: FakeSyncServer.userId)
    }
}
