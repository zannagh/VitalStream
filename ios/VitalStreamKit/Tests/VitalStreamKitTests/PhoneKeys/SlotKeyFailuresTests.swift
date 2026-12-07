import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The never-opens rule: failures count only while protected data is available, and only 3 on 2 days make a key lost.
final class SlotKeyFailuresTests {
    private let folder = SlotFolder()
    private let dayMs: Int64 = 86_400_000
    private let startMs: Int64 = 1_767_225_600_000

    deinit {
        folder.remove()
    }

    @Test func failuresWhileLockedNeverCount() throws {
        _ = try folder.store()
        for day in 0..<5 {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
                try self.open(available: false, atMs: self.startMs + Int64(day) * self.dayMs, failing: true)
            }
        }
        #expect(!FileManager.default.fileExists(atPath: folder.url.appendingPathComponent(SlotKeyFailures.fileName).path))
    }

    @Test func threeFailuresOnOneDayAreStillRetried_ButTwoDaysMakeTheKeyLost() throws {
        _ = try folder.store()
        for minute in 0..<3 {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
                try self.open(available: true, atMs: self.startMs + Int64(minute) * 60_000, failing: true)
            }
        }
        #expect(throws: PhoneManifestSigningError.slotKeyLost) {
            try self.open(available: true, atMs: self.startMs + self.dayMs, failing: true)
        }
    }

    @Test func aKeyThatOpensClearsTheCount() throws {
        _ = try folder.store()
        for day in 0..<2 {
            #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
                try self.open(available: true, atMs: self.startMs + Int64(day) * self.dayMs, failing: true)
            }
        }
        _ = try open(available: true, atMs: startMs + 2 * dayMs, failing: false)
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
            try self.open(available: true, atMs: self.startMs + 3 * self.dayMs, failing: true)
        }
    }

    /// The key file the store opens is always in the slot folder.
    @Test func theKeyFileIsInTheSlotFolder() throws {
        _ = try folder.store()
        var seen: URL?
        _ = try PhoneSlotSealer.opening(slotFolder: folder.url, protectedDataAvailable: true, nowMs: startMs) { url in
            seen = url
            return .software(P256.KeyAgreement.PrivateKey())
        }
        #expect(seen?.deletingLastPathComponent().standardizedFileURL == folder.url.standardizedFileURL)
        #expect(seen?.lastPathComponent == PhoneSlotSealer.keyFileName)
    }

    @discardableResult
    private func open(available: Bool, atMs: Int64, failing: Bool) throws -> PhoneSlotSealer {
        try PhoneSlotSealer.opening(slotFolder: folder.url, protectedDataAvailable: available, nowMs: atMs) { _ in
            guard !failing else {
                throw PhoneManifestSigningError.slotKeyUnavailable
            }
            return .software(P256.KeyAgreement.PrivateKey())
        }
    }
}
