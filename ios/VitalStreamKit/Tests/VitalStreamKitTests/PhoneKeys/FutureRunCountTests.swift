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

    /// A slow phone: the server is ahead, and the manifests carry the time from before the phone's clock went back. They
    /// are future against the phone's clock, the earlier one, so they count; against the server's they would not.
    @Test func aSlowPhoneCountsAgainstItsOwnClock() {
        let ahead = Self.today + 3 * Self.day
        let recent = Array(repeating: ahead, count: 16)[...]
        let (count, next) = FutureRunCount().adding(atMs: ahead, recentMs: recent, nowMs: Self.today, serverMs: ahead)
        #expect(count == 17)
        #expect(next == FutureRunCount(measured: 17, unmeasured: 0))
    }

    /// Exactly a day ahead is not future; one millisecond more is. The same bound as a correction's.
    @Test func exactlyAtTheLeadIsNotFuture() {
        let lead = PhoneManifestCorrections.leadMs
        let atLead = Array(repeating: Self.today + lead, count: 3)[...]
        let past = Array(repeating: Self.today + lead + 1, count: 3)[...]
        let cases: [(atMs: Int64, recent: ArraySlice<Int64>, count: Int)] = [
            (Self.today + lead, past, 0),
            (Self.today + lead + 1, atLead, 1),
            (Self.today + lead + 1, past, 4),
        ]
        for item in cases {
            let (count, _) = FutureRunCount().adding(atMs: item.atMs, recentMs: item.recent, nowMs: Self.today, serverMs: Self.today)
            #expect(count == item.count, "\(item.atMs - Self.today) ms ahead")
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
