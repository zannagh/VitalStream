import Foundation
import Testing
@testable import VitalStreamKit

/// App Lock locks again only after more than a minute in the background, counted from leaving to coming back.
struct AwayTimerTests {
    private let left = Date(timeIntervalSince1970: 1_800_000_000)

    @Test func moreThanAMinuteAwayLocks_AMinuteDoesNot() {
        var timer = AwayTimer()
        timer.wentToBackground(at: left)
        let afterAMinute = timer.cameBack(at: left.addingTimeInterval(60))
        timer.wentToBackground(at: left)
        let afterMore = timer.cameBack(at: left.addingTimeInterval(61))
        #expect(!afterAMinute)
        #expect(afterMore)
    }

    @Test func comingBackWithoutLeavingDoesNotLock_AndEachAbsenceCountsAlone() {
        var timer = AwayTimer()
        let neverLeft = timer.cameBack(at: left)
        timer.wentToBackground(at: left)
        _ = timer.cameBack(at: left.addingTimeInterval(5))
        let backAgain = timer.cameBack(at: left.addingTimeInterval(500))
        #expect(!neverLeft)
        #expect(!backAgain)
    }
}
