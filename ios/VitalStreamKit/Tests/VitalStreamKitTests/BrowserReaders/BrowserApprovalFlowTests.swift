import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct BrowserApprovalFlowTests {
    @Test func scansVectorAndGrantsOnlyChosenGroupsUntilDisplayedExpiry() async throws {
        let kit = try await BrowserFlowFixture()
        let proposal = try await kit.proposal()
        #expect(proposal.words == kit.words)
        #expect(proposal.listed.contains { $0.group == "activity" })
        try await kit.approve()
        let grant = try #require(kit.transport.reader.withLock { $0 })
        #expect(grant.groups.map(\.group) == ["activity"])
        #expect(grant.expiresAtMs == CredentialGrantBuilder.ms(kit.end))
        let pin = try kit.pin()
        #expect(pin.counter == 2)
        #expect(pin.manifestHash == kit.transport.server.head.withLock { $0 })
        let list = try await kit.flow.client.list()
        #expect(list?.map(\.id) == [grant.grantId])
        try await kit.stop(grant.grantId)
        #expect(try kit.pin().grants.isEmpty)
        #expect(try await kit.flow.client.list() == [])
    }

    @Test func refusesBeforeOpeningKeysOrPostingIfOwnerDoesNotAuthenticate() async throws {
        let kit = try await BrowserFlowFixture()
        kit.owner.allows = false
        let proposal = try await kit.proposal()
        await #expect(throws: BrowserApprovalNotAuthenticated()) {
            try await kit.flow.approve(proposal, choice: kit.choice, expiresAt: kit.end, phone: kit.phone)
        }
        #expect(kit.opens.withLock { $0 } == 0)
        #expect(!kit.transport.calls.withLock { $0 }.contains { $0.hasPrefix("POST ") })
        #expect(try !kit.hasPending())
    }

    @Test func refusesWrongServerAndAccountBeforeContactingServer() async throws {
        let kit = try await BrowserFlowFixture()
        let server = kit.qr.replacingOccurrences(of: kit.offer.server, with: "https://different.example")
        let account = kit.qr.replacingOccurrences(of: FakeSyncServer.userId.uuidString.lowercased(), with: UUID().uuidString.lowercased())
        await #expect(throws: BrowserReaderOfferError.otherServer) { _ = try await kit.proposal(server) }
        await #expect(throws: BrowserReaderOfferError.otherAccount) { _ = try await kit.proposal(account) }
        #expect(kit.transport.calls.withLock { $0 }.isEmpty)
    }

    @Test func rejectsDuplicateQRMembers() async throws {
        let kit = try await BrowserFlowFixture()
        let repeated = kit.qr.replacingOccurrences(of: "{\"v\":1,", with: "{\"v\":1,\"v\":1,")
        #expect(throws: BrowserReaderOfferError.malformed) { try BrowserReaderOffer(parsing: repeated) }
    }

    @Test(arguments: ["granted", "expired", "pending"])
    func rechecksTheRequestBeforeAuthentication(_ state: String) async throws {
        let kit = try await BrowserFlowFixture()
        let proposal = try await kit.proposal()
        kit.transport.requestState.withLock { $0 = state }
        kit.transport.requestExpired.withLock { $0 = state == "pending" }
        await #expect(throws: BrowserRequestMismatch.notPending) {
            try await kit.flow.approve(proposal, choice: kit.choice, expiresAt: kit.end, phone: kit.phone)
        }
        #expect(kit.opens.withLock { $0 } == 0)
        #expect(!kit.transport.calls.withLock { $0 }.contains { $0.hasPrefix("POST ") })
    }

    @Test func catchesUpWithAConcurrentManifestAndPreservesItsGrant() async throws {
        let kit = try await BrowserFlowFixture()
        let proposal = try await kit.proposal()
        let original = try kit.pin()
        let otherGrant = ManifestGrant(grantId: UUID(), hash: Data(repeating: 3, count: 32))
        let otherSlots = FakeManifestSlots([original.userId: PhoneManifestSlot(base: .confirmed(original))])
        let keys = try kit.phone.store.heldKeys(pin: original, opener: kit.phone.opener(), groups: [])
        let next = try CredentialGrantBuilder.next(after: original, adding: otherGrant, dropping: [])
        try await PhoneChange0Sender(device: kit.transport, userId: original.userId).sign(
            next, identityKey: keys.identityKey(), slots: otherSlots, clock: SigningClock(now: kit.phone.now(), server: kit.phone.now()))
        #expect(try kit.pin().counter == 1)
        try await kit.approve(proposal)
        let resulting = try kit.pin()
        #expect(resulting.counter == 3)
        #expect(resulting.grants.count == 2)
        #expect(resulting.grants.contains(otherGrant))
        #expect(resulting.manifestHash == kit.transport.server.head.withLock { $0 })
    }

    @Test func reconcilesLostManifestReplyBeforeSendingTheGrant() async throws {
        let kit = try await BrowserFlowFixture()
        kit.transport.server.loseNextManifestReply.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await kit.approve() }
        #expect(try kit.hasPending())
        #expect(kit.transport.uploads.withLock { $0 }.isEmpty)
        try await kit.flow.retry(phone: kit.phone)
        let posted = kit.transport.server.manifestUploads.withLock { $0 }
        #expect(posted.count == 2)
        #expect(posted.first == posted.last)
        #expect(try kit.pin().counter == 2)
        #expect(try kit.pin().manifestHash == kit.transport.server.head.withLock { $0 })
        #expect(kit.transport.uploads.withLock { $0 }.count == 1)
    }

    @Test func aManifestThatWinsTheUploadRaceIsKeptWhenTheApprovalRetries() async throws {
        let kit = try await BrowserFlowFixture()
        let pin = try kit.pin()
        let competitor = ManifestGrant(grantId: UUID(), hash: Data(repeating: 4, count: 32))
        let otherSlots = FakeManifestSlots([pin.userId: PhoneManifestSlot(base: .confirmed(pin))])
        let keys = try kit.phone.store.heldKeys(pin: pin, opener: kit.phone.opener(), groups: [])
        let next = try CredentialGrantBuilder.next(after: pin, adding: competitor, dropping: [])
        let competing = try PhoneManifestSigner.sign(
            next, identityKey: keys.identityKey(), slots: otherSlots, clock: SigningClock(now: kit.phone.now(), server: kit.phone.now()))
        kit.transport.competingManifest.withLock { $0 = competing }
        await #expect(throws: DeviceSessionError.conflict) { try await kit.approve() }
        #expect(kit.transport.uploads.withLock { $0 }.isEmpty)
        let outbox = BrowserApprovalOutbox(folder: kit.phone.store.folder, userId: pin.userId)
        let saved = try #require(try outbox.load().pending?.body)
        try await kit.retry()
        #expect(kit.transport.uploads.withLock { $0 } == [saved])
        #expect(try kit.pin().grants.contains(competitor))
        #expect(try kit.pin().manifestHash == kit.transport.server.head.withLock { $0 })
    }

    @Test func lostGrantReplySettlesFromTheReaderList() async throws {
        let kit = try await BrowserFlowFixture()
        kit.transport.reply.withLock { $0 = .loseReply }
        try await kit.approve()
        #expect(try !kit.hasPending())
        #expect(kit.transport.uploads.withLock { $0 }.count == 1)
    }

    @Test(arguments: ["live", "stopped", "missing", "unreadable", "expired"])
    func retriesTheSameUploadAndSettlesDefinitiveResults(_ outcome: String) async throws {
        let kit = try await BrowserFlowFixture()
        kit.transport.reply.withLock { $0 = .loseReply }
        kit.transport.listUnavailable.withLock { $0 = true }
        await #expect(throws: BrowserApprovalFlowError.unconfirmed) { try await kit.approve() }
        #expect(try kit.hasPending())
        kit.transport.reply.withLock { $0 = .refused("unknown_request") }
        kit.transport.listUnavailable.withLock { $0 = outcome == "unreadable" }
        kit.transport.stopped.withLock { $0 = outcome == "stopped" }
        if outcome == "missing" { kit.transport.reader.withLock { $0 = nil } }
        if outcome == "expired" { kit.now.withLock { $0 = kit.end } }
        let expected: [String: BrowserApprovalFlowError] = [
            "stopped": .stopped, "unreadable": .unconfirmed, "expired": .ended,
        ]
        if outcome == "missing" {
            // The server refused and lists no such reader: its reason reaches the person.
            await #expect(throws: BrowserGrantUploadRefused(reason: "unknown_request")) { try await kit.flow.retry(phone: kit.phone) }
        } else if let failure = expected[outcome] {
            await #expect(throws: failure) { try await kit.flow.retry(phone: kit.phone) }
        } else {
            try await kit.flow.retry(phone: kit.phone)
        }
        let bodies = kit.transport.uploads.withLock { $0 }
        #expect(bodies.count == (outcome == "expired" ? 1 : 2))
        #expect(bodies.first == bodies.last)
        #expect(try kit.hasPending() == (outcome == "unreadable"))
        #expect(try kit.pin().counter == 2)
        if outcome == "missing" {
            kit.transport.requestState.withLock { $0 = "pending" }
            await #expect(throws: BrowserApprovalFlowError.newCode) { try await kit.approve() }
            #expect(kit.transport.uploads.withLock { $0 } == bodies)
        }
    }
}
