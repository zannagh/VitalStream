import Foundation
import Testing
@testable import VitalStreamKit

/// A crash or a full disk at every step of setting a recovery aside and of continuing it, then a relaunch: the recovery is
/// either active or set aside, whole, and never both or neither.
@MainActor
struct SetAsideCrashTests {
    private let kit = SetAsideKit()

    /// The app is opened on whatever is kept now: the recovery `before` is active as it was, or is set aside, and then
    /// continuing it gives back every file and credential.
    private func expectWhole(_ before: KeptState, _ record: PairingRecord, _ step: String) async throws {
        let store = kit.launched()
        if store.state == .recovering(record) {
            #expect(store.setAside.isEmpty, "\(step)")
        } else {
            #expect(store.state == .enterServer, "\(step)")
            #expect(store.setAside.map(\.accountId) == [record.accountId], "\(step)")
            let aside = try kit.state()
            #expect(aside.credentials.isEmpty && kit.activeFiles(aside).isEmpty, "\(step)")
            await kit.resume(try #require(store.setAside.first?.id), store)
            #expect(store.state == .recovering(record) && store.setAside.isEmpty, "\(step)")
        }
        let after = try kit.state()
        #expect(after.credentials == before.credentials, "\(step)")
        #expect(kit.activeFiles(after) == kit.activeFiles(before), "\(step)")
    }

    @Test func aCrashAtAnyStepOfSettingAside() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        let states = try await kit.states { #expect(await kit.setAside(store)) }
        #expect(states.count >= 10)
        #expect(kit.activeFiles(before).count == 2 && before.credentials.count == 5)
        for (index, state) in states.enumerated() {
            try kit.restore(state)
            try await expectWhole(before, record, "crash before change \(index)")
        }
    }

    @Test func aCrashAtAnyStepOfContinuing() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let id = try #require(store.setAside.first?.id)
        let states = try await kit.states { await kit.resume(id, store) }
        #expect(states.count >= 8)
        for (index, state) in states.enumerated() {
            try kit.restore(state)
            try await expectWhole(before, record, "crash before change \(index)")
        }
    }

    @Test func aFullDiskAtAnyStepOfSettingAside() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        var index = 0
        var wasFull = true
        while wasFull {
            try kit.restore(before)
            let store = kit.launched()
            var left = false
            wasFull = await kit.fail(from: index) { left = await kit.setAside(store) }
            // Before the copy is safe nothing changed, and the app says so; after it the recovery is set aside.
            #expect(left == (store.state == .enterServer))
            if !left {
                #expect(store.notice == PairingTexts.notSetAside)
                #expect(try kit.state() == before)
            }
            try await expectWhole(before, record, "full disk from change \(index)")
            index += 1
        }
        #expect(index >= 4)
    }

    @Test func aFullDiskAtAnyStepOfContinuing() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let first = kit.launched()
        #expect(await kit.setAside(first))
        let aside = try kit.state()
        var index = 0
        var wasFull = true
        while wasFull {
            try kit.restore(aside)
            let store = kit.launched()
            let id = try #require(store.setAside.first?.id)
            wasFull = await kit.fail(from: index) { await kit.resume(id, store) }
            if store.state == .enterServer {
                #expect(store.notice == PairingTexts.notContinued)
            }
            try await expectWhole(before, record, "full disk from change \(index)")
            index += 1
        }
        #expect(index >= 3)
    }

    @Test func aKeychainThatRefusesToSaveLeavesTheRecoverySetAside() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        kit.credentials.failSaves(true)
        await kit.resume(try #require(store.setAside.first?.id), store)
        #expect(store.state == .enterServer && store.setAside.count == 1)
        kit.credentials.failSaves(false)
        try await expectWhole(before, record, "refused save")
    }
}
