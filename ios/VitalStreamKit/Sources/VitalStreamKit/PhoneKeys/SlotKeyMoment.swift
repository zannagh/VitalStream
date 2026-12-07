import Darwin
import Foundation

/// A moment for the never-opens rule: the wall clock, and within one boot a clock nobody can set. Spans between two
/// moments of the same boot use the second; across boots only the wall clock is there.
struct SlotKeyMoment: Equatable, Sendable {
    static let size = 32

    let wallMs: Int64
    /// Time since boot, sleep included.
    let uptimeMs: Int64
    /// The boot's id (16 bytes), or 16 zero bytes when the system gives none.
    let boot: Data

    static func now() -> SlotKeyMoment {
        SlotKeyMoment(
            wallMs: Int64(Date().timeIntervalSince1970 * 1000),
            uptimeMs: Int64(clock_gettime_nsec_np(CLOCK_MONOTONIC) / 1_000_000),
            boot: bootId())
    }

    /// How long after `earlier` this moment is.
    func since(_ earlier: SlotKeyMoment) -> Int64 {
        let sameBoot = boot == earlier.boot && boot != Data(count: 16)
        return sameBoot ? uptimeMs - earlier.uptimeMs : wallMs - earlier.wallMs
    }

    func encoded() -> Data {
        Self.bytes(wallMs) + Self.bytes(uptimeMs) + boot
    }

    static func decode(_ data: Data) -> SlotKeyMoment {
        let start = data.startIndex
        return SlotKeyMoment(
            wallMs: number(data[start..<start + 8]), uptimeMs: number(data[start + 8..<start + 16]),
            boot: Data(data[start + 16..<start + 32]))
    }

    private static func bytes(_ value: Int64) -> Data {
        Data((0..<8).reversed().map { UInt8(truncatingIfNeeded: value >> ($0 * 8)) })
    }

    private static func number(_ data: Data) -> Int64 {
        data.reduce(Int64(0)) { $0 << 8 | Int64($1) }
    }

    private static func bootId() -> Data {
        var size = 0
        guard sysctlbyname("kern.bootsessionuuid", nil, &size, nil, 0) == 0, size > 0 else {
            return Data(count: 16)
        }
        var buffer = [CChar](repeating: 0, count: size)
        guard sysctlbyname("kern.bootsessionuuid", &buffer, &size, nil, 0) == 0,
              let id = UUID(uuidString: String(cString: buffer))
        else {
            return Data(count: 16)
        }
        return withUnsafeBytes(of: id.uuid) { Data($0) }
    }
}
