import Foundation

/// What the phone does before it signs. The server's time can only cause a question: it never blocks signing and never
/// sets the date.
public enum SigningTime: Equatable, Sendable {
    case sign(atMs: Int64)
    /// Ask the owner whether this date is right.
    case ask(atMs: Int64, [SigningTimeReason])
    /// The last manifest is future-dated: only a time correction may follow.
    case repair
    /// The phone's clock cannot be used.
    case unusable

    private static let minuteMs: Int64 = 60_000
    private static let dayMs = 24 * 60 * minuteMs

    public static func decide(nowMs: Int64, serverMs: Int64?, lastMs: Int64?) -> SigningTime {
        guard nowMs >= 1 else {
            return .unusable
        }
        // All three times are at least 1 where they are subtracted, so nothing overflows.
        var reasons: [SigningTimeReason] = []
        if let lastMs {
            if lastMs - nowMs > dayMs {
                return .repair
            }
            if nowMs - lastMs > 30 * dayMs {
                reasons.append(.longAgo)
            }
        } else {
            reasons.append(.noLast)
        }
        if let serverMs, serverMs >= 1 {
            if abs(nowMs - serverMs) > 10 * minuteMs {
                reasons.append(.serverDiffers)
            }
        } else {
            reasons.append(.serverMissing)
        }
        let at = max(nowMs, lastMs ?? 0)
        return reasons.isEmpty ? .sign(atMs: at) : .ask(atMs: at, reasons)
    }
}
