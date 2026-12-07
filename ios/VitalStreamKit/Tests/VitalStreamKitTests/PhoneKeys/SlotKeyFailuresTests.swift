import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The never-opens rule: only Secure Enclave failures while protected data is available count, three of them at least a
/// day apart (by the boot's own clock where it can) make a key lost, and failures older than a week are forgotten.
final class SlotKeyFailuresTests {
    private let folder = SlotFolder()
    private let hourMs: Int64 = 3_600_000
    private let boot = Data(repeating: 7, count: 16)

    deinit {
        folder.remove()
    }

    @Test func failuresWhileLockedOrOfTheFileNeverCount() throws {
        _ = try folder.store()
        for day in 0..<5 {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
                try self.open(available: false, at: self.moment(hours: Int64(day) * 24), failing: SlotKeyUnopenable())
            }
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
                try self.open(
                    available: true, at: self.moment(hours: Int64(day) * 24),
                    failing: PhoneManifestSigningError.slotKeyUnavailable)
            }
        }
        #expect(!FileManager.default.fileExists(atPath: folder.url.appendingPathComponent(SlotKeyFailures.fileName).path))
    }

    @Test func threeFailuresMakeTheKeyLostOnlyOnceADayLiesBetweenTheFirstAndTheLast() throws {
        _ = try folder.store()
        for hours: Int64 in [0, 1, 23] {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) { try self.open(at: self.moment(hours: hours)) }
        }
        #expect(throws: PhoneManifestSigningError.slotKeyLost) { try self.open(at: self.moment(hours: 24)) }
    }

    /// Within one boot the wall clock does not count: setting it two days ahead does not make a day pass.
    @Test func withinOneBootTheClockNobodyCanSetCounts() throws {
        _ = try folder.store()
        for hours: Int64 in [0, 1, 2] {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
                try self.open(at: self.moment(hours: hours, wallHours: hours * 24))
            }
        }
        // Across a restart only the wall clock is there.
        #expect(throws: PhoneManifestSigningError.slotKeyLost) {
            try self.open(at: self.moment(hours: 1, wallHours: 25, boot: Data(repeating: 8, count: 16)))
        }
    }

    @Test func failuresOlderThanAWeekOrAfterNowAreForgotten() throws {
        _ = try folder.store()
        for hours: Int64 in [0, 1] {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) { try self.open(at: self.moment(hours: hours)) }
        }
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) { try self.open(at: self.moment(hours: 8 * 24)) }
        // A clock set back forgets what lies after it.
        let other = Data(repeating: 9, count: 16)
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
            try self.open(at: self.moment(hours: 0, wallHours: 2, boot: other))
        }
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
            try self.open(at: self.moment(hours: 30, wallHours: 32, boot: other))
        }
    }

    @Test func aKeyThatOpensClearsTheCount() throws {
        _ = try folder.store()
        for hours: Int64 in [0, 30] {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) { try self.open(at: self.moment(hours: hours)) }
        }
        _ = try open(at: moment(hours: 31), failing: nil)
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) { try self.open(at: self.moment(hours: 60)) }
    }

    /// The key file the store opens is always in the slot folder, which is left out of backups before anything is written.
    @Test func theKeyFileIsInTheSlotFolder_AndTheFolderIsLeftOutOfBackupsFirst() throws {
        try FilePhoneManifestSlots.prepare(folder.url)
        #expect(try folder.url.resourceValues(forKeys: [.isExcludedFromBackupKey]).isExcludedFromBackup == true)
        var seen: URL?
        _ = try PhoneSlotSealer.opening(slotFolder: folder.url, protectedDataAvailable: true, now: moment(hours: 0)) { url in
            seen = url
            return .software(P256.KeyAgreement.PrivateKey())
        }
        #expect(seen?.deletingLastPathComponent().standardizedFileURL == folder.url.standardizedFileURL)
        #expect(seen?.lastPathComponent == PhoneSlotSealer.keyFileName)
    }

    @Test func aMomentRoundTrips() {
        let now = SlotKeyMoment.now()
        #expect(SlotKeyMoment.decode(now.encoded()) == now)
        #expect(now.encoded().count == SlotKeyMoment.size)
    }

    private func moment(hours: Int64, wallHours: Int64? = nil, boot: Data? = nil) -> SlotKeyMoment {
        SlotKeyMoment(
            wallMs: 1_767_225_600_000 + (wallHours ?? hours) * hourMs, uptimeMs: 10_000 + hours * hourMs, boot: boot ?? self.boot)
    }

    @discardableResult
    private func open(
        available: Bool = true, at now: SlotKeyMoment, failing: (any Error)? = SlotKeyUnopenable()
    ) throws -> PhoneSlotSealer {
        try PhoneSlotSealer.opening(slotFolder: folder.url, protectedDataAvailable: available, now: now) { _ in
            if let failing {
                throw failing
            }
            return .software(P256.KeyAgreement.PrivateKey())
        }
    }
}
