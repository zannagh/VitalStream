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

    @Test func aCrashAtAnyStepOfTheRepair() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        let crashes = try await kit.states { #expect(await kit.setAside(store)) }
        for (crash, state) in crashes.enumerated() {
            try kit.restore(state)
            let repairs = try await kit.states { _ = kit.launched() }
            for (index, repair) in repairs.enumerated() {
                try kit.restore(repair)
                try await expectWhole(before, record, "crash \(crash), then before change \(index) of the repair")
            }
        }
    }

    @Test func aCrashWhileContinuingOverNewerKeysLosesNeither() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let id = try #require(store.setAside.first?.id)
        let newer = Data("newer keys of the same account".utf8)
        try newer.write(to: kit.folder.appendingPathComponent(PhoneRootKeyStore.fileName(FakeSyncServer.userId)))
        let states = try await kit.states { await kit.resume(id, store, keepingOtherKeys: true) }
        #expect(states.count >= 10)
        for (index, state) in states.enumerated() {
            let step = "crash before change \(index)"
            try kit.restore(state)
            let next = kit.launched()
            if next.state == .enterServer {
                let recovery = try #require(next.setAside.first { !$0.isKeysOnly }, "\(step)")
                await kit.resume(recovery.id, next, keepingOtherKeys: true)
            }
            #expect(next.state == .recovering(record), "\(step)")
            let after = try kit.state()
            #expect(after.credentials == before.credentials && kit.activeFiles(after) == kit.activeFiles(before), "\(step)")
            // Once, as an entry of its own.
            #expect(next.setAside.map(\.isKeysOnly) == [true], "\(step)")
            let entry = try #require(next.setAside.first?.id)
            #expect(try kit.parking(next).parked.open(entry).keys == newer, "\(step)")
        }
    }

    @Test(arguments: [CredentialSlot.pairing, .pendingSecret, .deviceSecret, .deviceKey])
    func aKeychainThatRefusesToDelete(_ slot: CredentialSlot) async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        kit.credentials.refuseDelete(of: slot)
        #expect(await kit.setAside(store) == (slot != .pairing))
        #expect((store.state == .enterServer) == (slot != .pairing))
        kit.credentials.refuseDelete(of: nil)
        try await expectWhole(before, record, "refused delete of \(slot)")
    }

    @Test func aPairingThatIsSavedAndReportedAsFailedIsShownAsStored() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        kit.credentials.failAfterSaving(.pairing)
        await kit.resume(try #require(store.setAside.first?.id), store)
        #expect(store.state == .recovering(record) && store.setAside.isEmpty && store.notice == nil)
        #expect(try kit.state().credentials == before.credentials)
    }

    @Test func anOlderCopyOfTheSameDeviceNeverReplacesTheNewerOne() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let old = try #require(try kit.state().files.first { $0.key.hasSuffix(".parked") })
        let oldId = try #require(store.setAside.first?.id)
        await kit.resume(oldId, store)
        let rotated = DeviceSecret.random().bytes
        try kit.credentials.save(rotated, in: .deviceSecret)
        let newer = try kit.state()
        // The older copy is back, as if deleting it had failed, until the recovery is set aside again.
        try old.value.write(to: kit.folder.appendingPathComponent(old.key))
        #expect(await kit.setAside(store))
        try old.value.write(to: kit.folder.appendingPathComponent(old.key))
        kit.list(store)
        #expect(store.setAside.count == 1 && store.setAside.first?.id != oldId)
        // Even asked for the older one, the newer comes back.
        await kit.resume(oldId, store)
        #expect(store.state == .recovering(record))
        #expect(try kit.state().credentials == newer.credentials)
        #expect(kit.launched().setAside.isEmpty)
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
