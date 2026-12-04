import Foundation

@testable import VitalStreamKit

/// Signs the way the app will: try without an answer, show the question, and try again with the owner's answer given
/// `delay` seconds later, when the phone's clock (and the server's, if any) moved on by as much.
enum TimeAnswering {
    static func ms(_ date: Date) -> Int64 {
        Int64(date.timeIntervalSince1970 * 1000)
    }

    static func answering<Result>(
        _ now: Date, server: Date?, delay: TimeInterval = 30, _ body: (SigningClock) throws -> Result
    ) throws -> Result {
        do {
            return try body(SigningClock(now: now, server: server))
        } catch PhoneManifestSigningError.askOwner(let question) {
            let later = now.addingTimeInterval(delay)
            let yes = question.answered(atMs: ms(later))
            return try body(SigningClock(now: later, server: server?.addingTimeInterval(delay), confirmation: yes))
        }
    }

    /// The question the signer asks, or nil when it signs or fails for another reason.
    static func question(_ body: () throws -> Any) -> TimeQuestion? {
        do {
            _ = try body()
        } catch PhoneManifestSigningError.askOwner(let question) {
            return question
        } catch {}
        return nil
    }
}
