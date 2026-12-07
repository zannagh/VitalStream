import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// After a move, the phone re-approves an API key the server lists, and holds against a server that lies about it: only
/// after the owner typed back two of the client's words, never wider or longer than its own earlier grant unless the
/// owner widens it, with the key's listing replaced, a retry sending the same grant, and a way to stop the key.
final class CredentialReapprovalTests {
    let kit: ReapprovalKit

    init() throws {
        kit = try ReapprovalKit()
    }

    @Test func anApprovalAfterTheWords_SignsAGrantForTheKey_ListsItInAChange0_AndWrapsOnlyTheChosenGroups() async throws {
        let moved = try await kit.moved()
        let entry = try await kit.listed(groups: ["activity", "vitals"])
        let proposal = try CredentialGrantBuilder.proposal(entry, pin: moved.pin, nowMs: kit.nowMs)
        #expect(proposal.groups == ["activity", "vitals"] && proposal.earlierGroups == nil)
        #expect(throws: CredentialReapprovalError.wordsDoNotMatch) { try CredentialWordsCheck(for: entry).confirm([1: "no", 2: "words"]) }

        try await kit.approve(entry, groups: ["vitals"], moved: moved)

        let (grant, signed, wraps) = try kit.upload(0, pin: moved.pin)
        #expect(grant.credentialId == entry.id && grant.receiverKey == kit.receiver.publicKey.rawRepresentation)
        #expect(grant.groups.map(\.group) == ["vitals"] && wraps.count == 1)
        let change0 = try kit.manifest(0)
        #expect(change0.change == .none && change0.counter == moved.pin.counter + 1)
        #expect(change0.grants == [ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signed)))])
        let expected = try #require(moved.prepared.plan.keys.groups.first { $0.group == "vitals" })
        #expect(try kit.open(wraps[0], grant: grant) == expected.privateKey.rawRepresentation)
        #expect(try kit.pending(moved).load(entry.id) == nil)
        #expect(throws: VS1Error.unacceptableKey) { try kit.heldKeys(moved, groups: ["vitals"]).groupKey("activity", epoch: 2) }
    }

    @Test func confirmedWordsOfAnotherKey_AnUnreadableExpiry_OrAGroupThePhoneDoesNotList_AreRefusedBeforeAnythingIsSent() async throws {
        let moved = try await kit.moved()
        let other = try await kit.listed(groups: ["vitals"], id: UUID())
        let entry = try await kit.listed(groups: ["vitals"])
        let words = try kit.confirmedWords(other)
        await #expect(throws: CredentialReapprovalError.wordsDoNotMatch) {
            try await self.kit.approve(entry, words: words, choice: CredentialGrantChoice(groups: ["vitals"], expiresAt: self.kit.later), moved: moved)
        }
        let undated = try await kit.listed(groups: ["vitals"], expiresAt: "soon")
        #expect(throws: CredentialReapprovalError.unreadableExpiry) { try CredentialGrantBuilder.proposal(undated, pin: moved.pin, nowMs: self.kit.nowMs) }
        let sleep = try await kit.listed(groups: ["sleep"])
        #expect(throws: CredentialReapprovalError.groupNotListed) { try CredentialGrantBuilder.proposal(sleep, pin: moved.pin, nowMs: self.kit.nowMs) }
        #expect(kit.server.grantUploads.withLock { $0.isEmpty } && kit.server.manifestUploads.withLock { $0.isEmpty })
    }

    @Test func aSecondApproval_StaysWithinTheEarlierGrantUnlessWidened_AndReplacesItsListing() async throws {
        var moved = try await kit.moved()
        try await kit.approve(try await kit.listed(groups: ["vitals"]), groups: ["vitals"], moved: moved)
        let (_, first, _) = try kit.upload(0, pin: moved.pin)
        moved = try kit.refreshed(moved)
        let wider = try await kit.listed(groups: ["activity", "vitals"], grant: first)
        let proposal = try CredentialGrantBuilder.proposal(wider, pin: moved.pin, nowMs: kit.nowMs)
        #expect(proposal.groups == ["vitals"] && proposal.addableGroups == ["activity"] && proposal.earlierGroups == ["vitals"])

        let both = CredentialGrantChoice(groups: ["activity", "vitals"], expiresAt: proposal.expiresAt)
        await #expect(throws: CredentialReapprovalError.widensWithoutOwner) {
            try await self.kit.approve(wider, words: try self.kit.confirmedWords(wider), choice: both, moved: moved)
        }
        let widened = CredentialGrantChoice(groups: ["activity", "vitals"], expiresAt: proposal.expiresAt, widened: true)
        try await kit.approve(wider, words: try kit.confirmedWords(wider), choice: widened, moved: moved)
        let (second, signed, _) = try kit.upload(1, pin: moved.pin)
        #expect(try kit.manifest(1).grants == [ManifestGrant(grantId: second.grantId, hash: Data(SHA256.hash(data: signed)))])

        // A grant the server made up is no earlier grant: it was never in the phone's manifest.
        let forged = try await kit.listed(groups: ["activity", "vitals"], grant: try kit.forgedGrant(for: wider))
        #expect(try CredentialGrantBuilder.proposal(forged, pin: try kit.refreshed(moved).pin, nowMs: kit.nowMs).earlierGroups == nil)
    }

    @Test func aRetryAfterALostUploadSendsTheSameGrant_AndStoppingDropsTheListing() async throws {
        var moved = try await kit.moved()
        let entry = try await kit.listed(groups: ["vitals"])
        kit.server.failNextGrantUpload.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await self.kit.approve(entry, groups: ["vitals"], moved: moved) }
        let waiting = try #require(try kit.pending(moved).load(entry.id))
        moved = try kit.refreshed(moved)
        try await kit.approve(entry, groups: ["vitals"], moved: moved)
        #expect(kit.server.manifestUploads.withLock { $0.count } == 1)
        let (_, signed, _) = try kit.upload(0, pin: moved.pin)
        #expect(signed == waiting.grant)
        let left = try kit.pending(moved).load(entry.id)
        #expect(left == nil)

        moved = try kit.refreshed(moved)
        let granted = try await kit.listed(groups: ["vitals"], grant: signed)
        try await kit.stop(granted, moved: moved)
        #expect(try kit.manifest(1).grants.isEmpty)
        await #expect(throws: CredentialReapprovalError.notGranted) {
            try await self.kit.stop(try await self.kit.listed(groups: ["vitals"]), moved: try self.kit.refreshed(moved))
        }
    }
}
