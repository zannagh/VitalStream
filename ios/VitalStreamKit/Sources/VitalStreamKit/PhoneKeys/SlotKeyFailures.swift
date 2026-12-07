import Foundation

/// The never-opens rule for the slot key. A key file this phone's Secure Enclave can never open (a changed byte, another
/// phone's file) would otherwise answer "try again later" forever. A failure counts only while the phone is unlocked and
/// its protected data is available, when a working key always opens; after `limit` counted failures on at least `days`
/// different days (UTC) the key counts as lost, and so do the slots sealed to it. A key that opens clears the count.
///
/// The count is a plain file in the slot folder, `slot.key.failures`: the times of the last failures, 8 bytes each.
enum SlotKeyFailures {
    static let fileName = "slot.key.failures"
    static let limit = 3
    static let days = 2
    private static let kept = 16
    private static let dayMs: Int64 = 86_400_000

    /// Records a failure at `nowMs`; true when the key now counts as lost.
    static func record(_ folder: URL, nowMs: Int64) throws -> Bool {
        try SlotFiles.locked(folder, fileName) {
            let times = (try read(folder) + [nowMs]).suffix(kept)
            do {
                try SlotFiles.write(encode(Array(times)), folder, fileName, exclusive: false)
            } catch PhoneManifestSigningError.writtenNotFlushed {
                // The count is in place; only the folder's flush failed.
            }
            return times.count >= limit && Set(times.map { $0 / dayMs }).count >= days
        }
    }

    /// Forgets the failures once the key opened.
    static func clear(_ folder: URL) throws {
        try SlotFiles.locked(folder, fileName) {
            _ = unlink(folder.appendingPathComponent(fileName).path)
        }
    }

    private static func read(_ folder: URL) throws -> [Int64] {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(fileName)) else {
            return []
        }
        // A count that does not parse is started again: it can only delay the rule, never lose a key.
        guard data.count % 8 == 0 else {
            return []
        }
        return stride(from: 0, to: data.count, by: 8).map { start in
            data[data.startIndex + start..<data.startIndex + start + 8].reduce(Int64(0)) { $0 << 8 | Int64($1) }
        }
    }

    private static func encode(_ times: [Int64]) -> Data {
        Data(times.flatMap { time in (0..<8).reversed().map { UInt8(truncatingIfNeeded: time >> ($0 * 8)) } })
    }
}
