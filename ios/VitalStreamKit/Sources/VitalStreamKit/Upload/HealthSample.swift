import Foundation

/// One added sample as read from the health store, before sealing. Times are already truncated to microseconds.
public struct HealthSample: Equatable, Sendable {
    public let uuid: UUID
    public let type: String
    public let startMicros: Int64
    public let endMicros: Int64
    public let payload: SamplePayload

    public init(uuid: UUID, type: String, startMicros: Int64, endMicros: Int64, payload: SamplePayload) {
        self.uuid = uuid
        self.type = type
        self.startMicros = startMicros
        self.endMicros = endMicros
        self.payload = payload
    }

    /// Microseconds since the Unix epoch, truncated (design §3), so the server stores exactly what was sealed. A date
    /// beyond what fits is cut off, since converting it would trap.
    public static func micros(_ date: Date) -> Int64 {
        let micros = (date.timeIntervalSince1970 * 1_000_000).rounded(.towardZero)
        guard !micros.isNaN else {
            return 0
        }
        return Int64(exactly: micros) ?? (micros < 0 ? .min : .max)
    }
}
