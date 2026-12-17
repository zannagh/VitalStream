import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// After a move, the phone re-approves an API key the server lists, and holds against a server that lies about it: only
/// after the owner typed back all eight of the client's words, never wider or longer than its own earlier grant unless the
/// owner widens it, with its own listing replaced, a retry sending the same grant, a refusal never resent, and Stop.
final class CredentialReapprovalTests {
    let kit: ReapprovalKit

    init() throws {
        kit = try ReapprovalKit()
    }

    @Test func anApprovalAfterAllEightWords_SignsAGrantForTheKey_ListsItInAChange0_AndWrapsOnlyTheChosenGroups() async throws {
        let moved = try await kit.moved()
        let entry = try await kit.listed(groups: ["activity", "vitals"])
        let proposal = try kit.proposal(entry, moved)
        #expect(proposal.groups == ["activity", "vitals"] && proposal.earlierGroups == nil && !proposal.canStop)
        let words = try entry.words()
        #expect(throws: CredentialReapprovalError.wordsDoNotMatch) { try CredentialWordsCheck(for: entry).confirm(words.dropLast().joined(separator: " ")) }
        #expect(throws: CredentialReapprovalError.wordsDoNotMatch) { try CredentialWordsCheck(for: entry).confirm(words.reversed().joined(separator: " ")) }

        try await kit.approve(entry, groups: ["vitals"], moved: moved)

        let (grant, signed, wraps) = try kit.upload(0, pin: moved.pin)
        #expect(grant.credentialId == entry.id && grant.receiverKey == kit.receiver.publicKey.rawRepresentation)
        #expect(grant.groups.map(\.group) == ["vitals"] && wraps.count == 1)
        let change0 = try kit.manifest(0)
        #expect(change0.change == .none && change0.counter == moved.pin.counter + 1)
        #expect(change0.grants == [ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signed)))])
        let expected = try #require(moved.prepared.plan.keys.groups.first { $0.group == "vitals" })
        #expect(try kit.open(wraps[0], grant: grant) == expected.privateKey.rawRepresentation)
        let record = try kit.records(moved).load(entry.id)
        #expect(record.granted == signed && record.pending == nil)
        #expect(throws: VS1Error.unacceptableKey) { try self.kit.heldKeys(moved, groups: ["vitals"]).groupKey("activity", epoch: 2) }
    }

    @Test func confirmedWordsOfAnotherKey_AnUnreadableOrPastExpiry_OrAnUnlistedGroup_AreRefusedBeforeAnythingIsSent() async throws {
        let moved = try await kit.moved()
        let other = try await kit.listed(groups: ["vitals"], id: UUID())
        let entry = try await kit.listed(groups: ["vitals"])
        let words = try kit.confirmedWords(other)
        await #expect(throws: CredentialReapprovalError.wordsDoNotMatch) {
            try await self.kit.approve(entry, words: words, choice: CredentialGrantChoice(groups: ["vitals"], expiresAt: self.kit.later), moved: moved)
        }
        let undated = try await kit.listed(groups: ["vitals"], expiresAt: "soon")
        #expect(throws: CredentialReapprovalError.unreadableExpiry) { try self.kit.proposal(undated, moved) }
        let past = try await kit.listed(groups: ["vitals"], expiresAt: "2026-01-01T00:00:00+00:00")
        #expect(throws: CredentialReapprovalError.lifetime) { try self.kit.proposal(past, moved) }
        let sleep = try await kit.listed(groups: ["sleep"])
        #expect(throws: CredentialReapprovalError.groupNotListed) { try self.kit.proposal(sleep, moved) }
        #expect(kit.server.grantUploads.withLock { $0.isEmpty } && kit.server.manifestUploads.withLock { $0.isEmpty })
    }

    @Test func aSecondApproval_TakesTheEarlierGrantFromThePhone_StaysWithinItUnlessWidened_AndRefusesAServerThatDisagrees() async throws {
        var moved = try await kit.moved()
        try await kit.approve(try await kit.listed(groups: ["vitals"]), groups: ["vitals"], moved: moved)
        let (_, first, _) = try kit.upload(0, pin: moved.pin)
        moved = try kit.refreshed(moved)

        // The server's answer carries no grant: the phone still knows its own.
        let wider = try await kit.listed(groups: ["activity", "vitals"])
        let proposal = try kit.proposal(wider, moved)
        #expect(proposal.groups == ["vitals"] && proposal.addableGroups == ["activity"] && proposal.earlierGroups == ["vitals"] && proposal.canStop)
        let forged = try await kit.listed(groups: ["activity", "vitals"], grant: try kit.forgedGrant(for: wider))
        #expect(throws: CredentialReapprovalError.serverDisagrees) { try self.kit.proposal(forged, moved) }

        let both = CredentialGrantChoice(groups: ["activity", "vitals"], expiresAt: proposal.expiresAt)
        await #expect(throws: CredentialReapprovalError.widensWithoutOwner) {
            try await self.kit.approve(wider, words: try self.kit.confirmedWords(wider), choice: both, moved: moved)
        }
        let same = try await kit.listed(groups: ["activity", "vitals"], grant: first)
        let widened = CredentialGrantChoice(groups: ["activity", "vitals"], expiresAt: proposal.expiresAt, widened: true)
        try await kit.approve(same, words: try kit.confirmedWords(same), choice: widened, moved: moved)
        let (second, signed, _) = try kit.upload(1, pin: moved.pin)
        #expect(try kit.manifest(1).grants == [ManifestGrant(grantId: second.grantId, hash: Data(SHA256.hash(data: signed)))])
    }

    @Test func aLostUploadIsRetriedWithTheSameGrant_ARefusedOneIsDropped_AndStopStillDropsItsListing() async throws {
        var moved = try await kit.moved()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.failNextGrantUpload.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await self.kit.approve(entry, groups: ["vitals"], moved: moved) }
        let waiting = try #require(try kit.records(moved).load(entry.id).pending)
        moved = try kit.refreshed(moved)
        try await kit.approve(entry, groups: ["vitals"], moved: moved)
        #expect(kit.server.manifestUploads.withLock { $0.count } == 1)
        let (_, first, _) = try kit.upload(0, pin: moved.pin)
        #expect(first == waiting.grant)

        moved = try kit.refreshed(moved)
        let again = try await kit.listed(groups: ["vitals"], grant: first)
        kit.server.refuseNextGrantUpload.withLock { $0 = .intake("wraps") }
        await #expect(throws: CredentialReapprovalError.refusedByServer(409)) { try await self.kit.approve(again, groups: ["vitals"], moved: moved) }
        let record = try kit.records(moved).load(entry.id)
        #expect(record.pending == nil && record.refused.count == 1)
        moved = try kit.refreshed(moved)
        #expect(try kit.proposal(again, moved).canStop)

        try await kit.stop(again, moved: moved)
        #expect(try kit.manifest(2).grants.isEmpty)
        let stopped = try kit.refreshed(moved)
        await #expect(throws: CredentialReapprovalError.notGranted) { try await self.kit.stop(again, moved: stopped) }
    }

    // Not the intake's final answer: the grant stays pending, to send again, and goes through once the server takes it.
    @Test(arguments: [FakeRefusal.intake("no_manifest"), .intake("not_listed"), .intake("a_new_reason"), .status(409), .status(400), .status(403), .status(422), .status(503)])
    func aRefusalThatIsNotFinal_KeepsTheGrantPending(_ refusal: FakeRefusal) async throws {
        var moved = try await kit.moved()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.refuseNextGrantUpload.withLock { $0 = refusal }
        await #expect(throws: (any Error).self) { try await self.kit.approve(entry, groups: ["vitals"], moved: moved) }
        let record = try kit.records(moved).load(entry.id)
        #expect(record.pending != nil && record.refused.isEmpty)
        moved = try kit.refreshed(moved)
        try await kit.approve(entry, groups: ["vitals"], moved: moved)
        #expect(try kit.records(moved).load(entry.id).pending == nil)
        #expect(kit.server.grantUploads.withLock { $0.count } == 1)
    }

    // A 409 the device middleware gives (no reason) reaches the phone as `conflict`: it is not a judgement of the grant.
    @Test func aLiveConflict_ReachesThePhoneAsConflict_AndKeepsTheGrantPending() async throws {
        let moved = try await kit.moved()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.refuseNextGrantUpload.withLock { $0 = .status(409) }
        await #expect(throws: DeviceSessionError.conflict) { try await self.kit.approve(entry, groups: ["vitals"], moved: moved) }
        #expect(try kit.records(moved).load(entry.id).pending != nil)
    }
}
