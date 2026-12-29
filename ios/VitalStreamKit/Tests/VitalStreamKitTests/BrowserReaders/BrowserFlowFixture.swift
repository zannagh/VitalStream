import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
final class BrowserFlowFixture {
    let qr: String
    let words: [String]
    let offer: BrowserReaderOffer
    let transport: BrowserFlowTransport
    let flow: BrowserApprovalFlow
    let owner = StubOwner()
    let now = Locked(FakeSyncServer.now.addingTimeInterval(60))
    let end = FakeSyncServer.now.addingTimeInterval(30 * 86_400 + 60.125)
    let choice = BrowserApprovalChoice(groups: ["activity"], days: 31)
    let opens = Locked(0)
    private let folder = SlotFolder()
    private let deviceKey = P256.KeyAgreement.PrivateKey()
    private let genesis: Genesis

    init() async throws {
        let vector = try VectorFile.load("vs1/browser-qr.json")["accepted"].array[0]
        qr = try vector["payload"].string
        words = try vector["words"].array.map { try $0.string }
        offer = try BrowserReaderOffer(parsing: qr)
        let fixture = try SyncFixture()
        let server = FakeMoveServer(fixture.server)
        genesis = try await GenesisKit.make(server: server, phoneId: fixture.record.deviceId, folder: folder, deviceKey: deviceKey)
        transport = BrowserFlowTransport(server: server, offer: offer, nowMs: CredentialGrantBuilder.ms(now.withLock { $0 }))
        flow = BrowserApprovalFlow(device: transport, userId: FakeSyncServer.userId, serverOrigin: offer.server)
    }

    deinit { folder.remove() }

    var phone: BrowserApprovalFlow.Phone {
        BrowserApprovalFlow.Phone(
            slots: genesis.slots, store: genesis.store, owner: owner,
            opener: { [deviceKey, opens] in
                opens.withLock { $0 += 1 }
                return .software(deviceKey)
            }, now: { [now] in now.withLock { $0 } })
    }

    func proposal(_ qr: String? = nil) async throws -> BrowserApprovalProposal {
        try await flow.proposal(qr ?? self.qr, slots: genesis.slots, now: phone.now())
    }

    func approve(_ proposal: BrowserApprovalProposal? = nil) async throws {
        let selected: BrowserApprovalProposal
        if let proposal { selected = proposal } else { selected = try await self.proposal() }
        var phone = phone
        do {
            try await flow.approve(selected, choice: choice, expiresAt: end, phone: phone)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            phone.confirmation = asked.answered(atMs: phone.clock.nowMs)
            try await flow.retry(phone: phone)
        }
    }

    func retry() async throws {
        var phone = phone
        do {
            try await flow.retry(phone: phone)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            phone.confirmation = asked.answered(atMs: phone.clock.nowMs)
            try await flow.retry(phone: phone)
        }
    }

    func stop(_ id: UUID) async throws {
        var phone = phone
        do {
            try await flow.stop(id, phone: phone)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            phone.confirmation = asked.answered(atMs: phone.clock.nowMs)
            try await flow.stop(id, phone: phone)
        }
    }

    func hasPending() throws -> Bool { try flow.hasPending(slotFolder: folder.url) }

    func pin() throws -> PhoneManifestPin {
        try genesis.slots.update(FakeSyncServer.userId) { slot in
            guard case .confirmed(let pin) = slot.base else { throw BrowserApprovalFlowError.noKeys }
            return pin
        }
    }
}
