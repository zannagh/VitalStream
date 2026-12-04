import Foundation

/// The owner's "yes" to one question. It covers a later question for the same purpose and the same manifest content, whose dates are within
/// 10 minutes of those shown and whose reasons were all shown, for 10 minutes from the answer by the phone's clock. An
/// answer before the question was asked counts for nothing.
public struct OwnerTimeConfirmation: Equatable, Sendable {
    static let windowMs: Int64 = 600_000

    let question: TimeQuestion
    let confirmedAtMs: Int64

    func covers(_ asked: TimeQuestion, nowMs: Int64) -> Bool {
        let age = nowMs - confirmedAtMs
        let drift = asked.shownAtMs - question.shownAtMs
        let datedDrift = asked.datedAtMs - question.datedAtMs
        return asked.purpose == question.purpose && asked.counter == question.counter
            && asked.manifestDigest == question.manifestDigest
            && asked.reasons.allSatisfy(question.reasons.contains)
            && confirmedAtMs >= question.askedAtMs && question.askedAtMs >= 1
            && age >= 0 && age <= Self.windowMs && drift >= -Self.windowMs && drift <= Self.windowMs
            && datedDrift >= -Self.windowMs && datedDrift <= Self.windowMs
    }
}
