import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone that holds the keys re-approves an API key the server lists, and holds against a server that lies about it: only
/// after the owner typed back all eight of the client's words, never wider or longer than its own earlier grant unless the
/// owner widens it, with its own listing replaced, a retry sending the same grant, a refusal never resent, and Stop.
final class CredentialReapprovalTests {
    let kit: ReapprovalKit

    init() throws {
        kit = try ReapprovalKit()
    }

    @Test func anApprovalAfterAllEightWords_SignsAGrantForTheKey_ListsItInAChange0_AndWrapsOnlyTheChosenGroups() async throws {
        let held = try await kit.held()
        let entry = try await kit.listed(groups: ["activity", "vitals"])
        let proposal = try kit.proposal(entry, held)
        #expect(proposal.groups == ["activity", "vitals"] && proposal.earlierGroups == nil && !proposal.canStop)
        let words = try entry.words()
        #expect(throws: CredentialReapprovalError.wordsDoNotMatch) { try CredentialWordsCheck(for: entry).confirm(words.dropLast().joined(separator: " ")) }
        #expect(throws: CredentialReapprovalError.wordsDoNotMatch) { try CredentialWordsCheck(for: entry).confirm(words.reversed().joined(separator: " ")) }

        try await kit.approve(entry, groups: ["vitals"], held: held)

        let (grant, signed, wraps) = try kit.upload(0, pin: held.pin)
        #expect(grant.credentialId == entry.id && grant.receiverKey == kit.receiver.publicKey.rawRepresentation)
        #expect(grant.groups.map(\.group) == ["vitals"] && wraps.count == 1)
        let change0 = try kit.manifest(0)
        #expect(change0.change == .none && change0.counter == held.pin.counter + 1)
        #expect(change0.grants == [ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signed)))])
        let expected = try #require(held.plan.keys.groups.first { $0.group == "vitals" })
        #expect(try kit.open(wraps[0], grant: grant) == expected.privateKey.rawRepresentation)
        let record = try kit.records(held).load(entry.id)
        #expect(record.granted == signed && record.pending == nil)
        let listedEpoch = try #require(held.pin.listed.first { $0.group == "activity" }).groupEpoch
        #expect(throws: VS1Error.unacceptableKey) { try self.kit.heldKeys(held, groups: ["vitals"]).groupKey("activity", epoch: listedEpoch) }
    }

    @Test func confirmedWordsOfAnotherKey_AnUnreadableOrPastExpiry_OrAnUnlistedGroup_AreRefusedBeforeAnythingIsSent() async throws {
        let held = try await kit.held()
        let other = try await kit.listed(groups: ["vitals"], id: UUID())
        let entry = try await kit.listed(groups: ["vitals"])
        let words = try kit.confirmedWords(other)
        await #expect(throws: CredentialReapprovalError.wordsDoNotMatch) {
            try await self.kit.approve(entry, words: words, choice: CredentialGrantChoice(groups: ["vitals"], expiresAt: self.kit.later), held: held)
        }
        let undated = try await kit.listed(groups: ["vitals"], expiresAt: "soon")
        #expect(throws: CredentialReapprovalError.unreadableExpiry) { try self.kit.proposal(undated, held) }
        let past = try await kit.listed(groups: ["vitals"], expiresAt: "2026-01-01T00:00:00+00:00")
        #expect(throws: CredentialReapprovalError.lifetime) { try self.kit.proposal(past, held) }
        let unlisted = try await kit.listed(groups: ["location"])
        #expect(throws: CredentialReapprovalError.groupNotListed) { try self.kit.proposal(unlisted, held) }
        #expect(kit.server.grantUploads.withLock { $0.isEmpty } && kit.server.manifestUploads.withLock { $0.isEmpty })
    }

    @Test func aSecondApproval_TakesTheEarlierGrantFromThePhone_StaysWithinItUnlessWidened_AndRefusesAServerThatDisagrees() async throws {
        var held = try await kit.held()
        try await kit.approve(try await kit.listed(groups: ["vitals"]), groups: ["vitals"], held: held)
        let (_, first, _) = try kit.upload(0, pin: held.pin)
        held = try kit.refreshed(held)

        // The server's answer carries no grant: the phone still knows its own.
        let wider = try await kit.listed(groups: ["activity", "vitals"])
        let proposal = try kit.proposal(wider, held)
        #expect(proposal.groups == ["vitals"] && proposal.addableGroups == ["activity"] && proposal.earlierGroups == ["vitals"] && proposal.canStop)
        let forged = try await kit.listed(groups: ["activity", "vitals"], grant: try kit.forgedGrant(for: wider))
        #expect(throws: CredentialReapprovalError.serverDisagrees) { try self.kit.proposal(forged, held) }

        let both = CredentialGrantChoice(groups: ["activity", "vitals"], expiresAt: proposal.expiresAt)
        await #expect(throws: CredentialReapprovalError.widensWithoutOwner) {
            try await self.kit.approve(wider, words: try self.kit.confirmedWords(wider), choice: both, held: held)
        }
        let same = try await kit.listed(groups: ["activity", "vitals"], grant: first)
        let widened = CredentialGrantChoice(groups: ["activity", "vitals"], expiresAt: proposal.expiresAt, widened: true)
        try await kit.approve(same, words: try kit.confirmedWords(same), choice: widened, held: held)
        let (second, signed, _) = try kit.upload(1, pin: held.pin)
        #expect(try kit.manifest(1).grants == [ManifestGrant(grantId: second.grantId, hash: Data(SHA256.hash(data: signed)))])
    }

    @Test func aLostUploadIsRetriedWithTheSameGrant_ARefusedOneIsDropped_AndStopStillDropsItsListing() async throws {
        var held = try await kit.held()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.failNextGrantUpload.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await self.kit.approve(entry, groups: ["vitals"], held: held) }
        let waiting = try #require(try kit.records(held).load(entry.id).pending)
        held = try kit.refreshed(held)
        try await kit.approve(entry, groups: ["vitals"], held: held)
        #expect(kit.server.manifestUploads.withLock { $0.count } == 1)
        let (_, first, _) = try kit.upload(0, pin: held.pin)
        #expect(first == waiting.grant)

        held = try kit.refreshed(held)
        let again = try await kit.listed(groups: ["vitals"], grant: first)
        kit.server.refuseNextGrantUpload.withLock { $0 = .intake("wraps") }
        await #expect(throws: CredentialReapprovalError.refusedByServer(409)) { try await self.kit.approve(again, groups: ["vitals"], held: held) }
        let record = try kit.records(held).load(entry.id)
        #expect(record.pending == nil && record.refused.count == 1)
        held = try kit.refreshed(held)
        #expect(try kit.proposal(again, held).canStop)

        try await kit.stop(again, held: held)
        #expect(try kit.manifest(2).grants.isEmpty)
        let stopped = try kit.refreshed(held)
        await #expect(throws: CredentialReapprovalError.notGranted) { try await self.kit.stop(again, held: stopped) }
    }

    // Not the intake's final answer: the grant stays pending, to send again, and goes through once the server takes it.
    @Test(arguments: [FakeRefusal.intake("no_manifest"), .intake("not_listed"), .intake("a_new_reason"), .status(409), .status(400), .status(403), .status(422), .status(503)])
    func aRefusalThatIsNotFinal_KeepsTheGrantPending(_ refusal: FakeRefusal) async throws {
        var held = try await kit.held()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.refuseNextGrantUpload.withLock { $0 = refusal }
        await #expect(throws: (any Error).self) { try await self.kit.approve(entry, groups: ["vitals"], held: held) }
        let record = try kit.records(held).load(entry.id)
        #expect(record.pending != nil && record.refused.isEmpty)
        held = try kit.refreshed(held)
        try await kit.approve(entry, groups: ["vitals"], held: held)
        #expect(try kit.records(held).load(entry.id).pending == nil)
        #expect(kit.server.grantUploads.withLock { $0.count } == 1)
    }

    // A 409 the device middleware gives (no reason) reaches the phone as `conflict`: it is not a judgement of the grant.
    @Test func aLiveConflict_ReachesThePhoneAsConflict_AndKeepsTheGrantPending() async throws {
        let held = try await kit.held()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.refuseNextGrantUpload.withLock { $0 = .status(409) }
        await #expect(throws: DeviceSessionError.conflict) { try await self.kit.approve(entry, groups: ["vitals"], held: held) }
        #expect(try kit.records(held).load(entry.id).pending != nil)
    }
}
