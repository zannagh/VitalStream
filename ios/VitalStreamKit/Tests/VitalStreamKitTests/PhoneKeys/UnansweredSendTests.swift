import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A change of keys whose answer never came: the app says that it may have arrived, offers to leave, and never again claims
/// that nothing was sent.
@MainActor
struct UnansweredSendTests {
    private let kit = RecoveredPhoneKit()

    nonisolated private static let errors: [(any Error, Bool)] = [
        (URLError(.timedOut), true), (URLError(.networkConnectionLost), true), (URLError(.cancelled), true),
        (APIError.status(500), true), (APIError.status(408), true), (APIError.unvouched, true), (APIError.notHTTP, true),
        (APIError.retryLater(after: 1), true), (DeviceSessionError.notPaired, true), (CredentialStoreError(status: -1), true),
        (URLError(.notConnectedToInternet), false), (URLError(.cannotFindHost), false), (URLError(.cannotConnectToHost), false),
        (APIError.status(404), false), (PhoneRecoveryRefusal.refused, false), (DeviceSessionError.unpaired, false),
        (DeviceSessionError.conflict, false), (CancellationError(), false),
    ]

    @Test(arguments: errors.indices)
    func onlyARefusalOrNoConnectionProvesThatNothingArrived(_ index: Int) {
        let (error, mayHaveArrived) = Self.errors[index]
        #expect((PhoneSendFailure.after(error) is PhoneSendFailure) == mayHaveArrived)
    }

    @Test func aRecoveryWithoutAnAnswerStaysOpen_UntilTheServerAnswers() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let store = kit.restarted()
        func send() async throws {
            try await store.sendingInRecovery { _ = try await kit.requestRecovery(held, server: server, record: record) }
        }

        // Surely not sent: nothing is open.
        server.downForPosts.withLock { $0 = URLError(.notConnectedToInternet) }
        await #expect(throws: URLError.self) { try await send() }
        #expect(!store.mayHaveSent)

        server.downForPosts.withLock { $0 = URLError(.timedOut) }
        await #expect(throws: PhoneSendFailure.mayHaveArrived) { try await send() }
        #expect(store.mayHaveSent)
        let leaveCase = RecoveryLeaveCase.decide(record, protectedDataAvailable: true) { try kit.folder.store() }
        #expect(leaveCase == .possiblySent)

        // Later failures prove nothing about the first send, a refusal neither.
        for later: any Error in [URLError(.notConnectedToInternet), DeviceSessionError.conflict] {
            server.downForPosts.withLock { $0 = later }
            await #expect(throws: PhoneSendFailure.mayHaveArrived) { try await send() }
            #expect(store.mayHaveSent)
        }

        server.downForPosts.withLock { $0 = nil }
        try await send()
        #expect(!store.mayHaveSent)
    }

    @Test func aTakeoverWithoutAnAnswerMayHaveArrived() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let store = kit.restarted()
        let server = FakeHandoffServer(answer: try kit.sealAnswer(held))
        server.loseReply.withLock { $0 = true }
        await #expect(throws: PhoneSendFailure.mayHaveArrived) {
            try await store.sendingInRecovery {
                _ = try await kit.takeOver(held, server: server, record: record, reportsLostReply: true)
            }
        }
        #expect(store.mayHaveSent && store.state == .recovering(record))
    }

    @Test func a401DuringAStepIsRemembered_AlsoWhileTheKitIsOpened() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let store = kit.restarted()
        await #expect(throws: DeviceSessionError.unpaired) {
            try await store.inRecovery { _ in throw DeviceSessionError.unpaired }
        }
        #expect(kit.memory.isRefused(record.deviceId))

        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        #expect(await kit.open(server).look == .enterKit)
        #expect(!kit.memory.isRefused(record.deviceId))
        server.down.withLock { $0 = DeviceSessionError.unpaired }
        await #expect(throws: DeviceSessionError.unpaired) {
            _ = try await store.prepareRecovery(
                code: held.plan.keys.recoveryCode, minKeyEpoch: 1, minCounter: 1, flow: PhoneRecoveryFlow(device: server))
        }
        #expect(kit.memory.isRefused(record.deviceId))
        let asked = server.asked.withLock { $0 }
        _ = await kit.open(server, onTap: false)
        #expect(server.asked.withLock { $0 } == asked)
    }

    @Test func aFaultOfThisPhoneIsNoAnswerOfTheServer() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        _ = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        server.down.withLock { $0 = POSIXError(.ENOSPC) }
        #expect(await kit.open(server).look == .obstacle(.thisPhone))
        #expect(kit.restarted().recoveryLastAnswer == nil)
    }

    // MARK: The old phone's side

    @Test func theHandoverIsNotedBeforeItIsSent_AndTakenBackOnlyWhenItSurelyDidNotArrive() async throws {
        defer { kit.remove() }
        let user = FakeSyncServer.userId
        let folder = kit.folder.url
        try FilePhoneManifestSlots.prepare(folder)
        let offer = PhoneHandoffSession(server: "https://vitalstream.test", accountId: user, deviceId: UUID()).offer
        func send(_ error: (any Error)?, keyEpoch: Int64) async throws {
            let server = FakeRecoveryServer(answer: Data())
            // This server knows no handoff: its own answer is a 403.
            server.down.withLock { $0 = error }
            _ = try await PhoneHandoffSender(device: server, userId: user).send(
                offer, upload: Curve25519.Signing.PrivateKey(), keyEpoch: keyEpoch, folder: folder, now: FakeSyncServer.now)
        }
        await #expect(throws: APIError.status(403)) { try await send(nil, keyEpoch: 1) }
        #expect(try PhoneKeyRetirement.marker(user, folder: folder) == nil)

        await #expect(throws: PhoneSendFailure.mayHaveArrived) { try await send(URLError(.timedOut), keyEpoch: 1) }
        let noted = try #require(try PhoneKeyRetirement.marker(user, folder: folder))

        // An earlier handover stays noted as it was.
        await #expect(throws: URLError.self) { try await send(URLError(.notConnectedToInternet), keyEpoch: 2) }
        #expect(try PhoneKeyRetirement.marker(user, folder: folder) == noted)
    }
}
