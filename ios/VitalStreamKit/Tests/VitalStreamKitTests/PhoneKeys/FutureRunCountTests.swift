import Foundation

import Testing
@testable import VitalStreamKit

/// Every order of signing with and without a server time, up to 17 manifests: the count never lets a 17th future-dated
/// manifest through, and a phone with a correct clock is stopped only by 17 in a row without a server time.
struct FutureRunCountTests {
    private static let day: Int64 = 86_400_000
    private static let today: Int64 = 1_767_225_600_000

    /// A fast phone: every manifest is a year ahead. Patterns are bit masks, bit i set when manifest i had a server time.
    @Test func aFastPhoneNeverSignsASeventeenthFutureManifest() {
        let fast = Self.today + 365 * Self.day
        for pattern in 0..<(1 << 17) {
            let signed = run(pattern, nowMs: fast, serverMs: Self.today)
            #expect(signed == 16, "pattern \(pattern)")
            if signed != 16 {
                return
            }
        }
    }

    @Test func aCorrectPhoneIsStoppedOnlyBySeventeenInARowWithoutAServerTime() {
        for pattern in 0..<(1 << 17) {
            let signed = run(pattern, nowMs: Self.today, serverMs: Self.today)
            var longest = 0
            var current = 0
            for index in 0..<17 {
                current = pattern & (1 << index) == 0 ? current + 1 : 0
                longest = max(longest, current)
            }
            let expected = longest > 16 ? 16 : 17
            #expect(signed == expected, "pattern \(pattern)")
            if signed != expected {
                return
            }
        }
    }

    /// Signs 17 manifests at `nowMs`, the server at `serverMs` where the pattern says so, and returns how many were allowed.
    private func run(_ pattern: Int, nowMs: Int64, serverMs: Int64) -> Int {
        var count = FutureRunCount()
        let times = (0..<17).map { nowMs + Int64($0) }
        for index in 0..<17 {
            let at = times[index]
            let recent = times[max(0, index - PhoneManifestCorrections.maxRun - 1)..<index]
            let server: Int64? = pattern & (1 << index) == 0 ? nil : serverMs
            let (future, next) = count.adding(atMs: at, recentMs: recent, nowMs: nowMs, serverMs: server)
            if future > PhoneManifestCorrections.maxRun {
                return index
            }
            count = next
        }
        return 17
    }
}
