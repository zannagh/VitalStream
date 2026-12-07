import Foundation

/// The never-opens rule for the slot key. A key file this phone's Secure Enclave can never open (a changed byte, another
/// phone's file) would otherwise answer "try again later" forever. Only a Secure Enclave key that could not be opened or
/// decoded counts (`SlotKeyUnopenable`), never a file that could not be read, and only while the phone is unlocked and
/// its protected data is available, when a working key always opens. After `limit` counted failures, the first and last
/// at least `minimumSpanMs` apart, the key counts as lost, and so do the slots sealed to it. Failures older than
/// `maximumAgeMs` are forgotten, and so is a failure that lies after now (a clock set back). A key that opens clears the
/// count. Spans use a clock nobody can set where both moments are of one boot (`SlotKeyMoment`).
///
/// The count is a plain file in the slot folder, `slot.key.failures`: the last failures, `SlotKeyMoment.size` bytes each.
enum SlotKeyFailures {
    static let fileName = "slot.key.failures"
    static let limit = 3
    static let minimumSpanMs: Int64 = 86_400_000
    static let maximumAgeMs: Int64 = 7 * 86_400_000
    private static let kept = 16

    /// Records a failure at `now`; true when the key now counts as lost.
    static func record(_ folder: URL, now: SlotKeyMoment) throws -> Bool {
        try SlotFiles.locked(folder, fileName) {
            let recent = try read(folder).filter { (0...maximumAgeMs).contains(now.since($0)) }
            let moments = Array((recent + [now]).suffix(kept))
            do {
                try SlotFiles.write(Data(moments.flatMap { $0.encoded() }), folder, fileName, exclusive: false)
            } catch PhoneManifestSigningError.writtenNotFlushed {
                // The count is in place; only the folder's flush failed.
            }
            return moments.count >= limit && moments[moments.count - 1].since(moments[0]) >= minimumSpanMs
        }
    }

    /// Forgets the failures once the key opened.
    static func clear(_ folder: URL) throws {
        try SlotFiles.locked(folder, fileName) {
            _ = unlink(folder.appendingPathComponent(fileName).path)
        }
    }

    private static func read(_ folder: URL) throws -> [SlotKeyMoment] {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(fileName)) else {
            return []
        }
        // A count that does not parse is started again: it can only delay the rule, never lose a key.
        guard data.count % SlotKeyMoment.size == 0 else {
            return []
        }
        return stride(from: 0, to: data.count, by: SlotKeyMoment.size).map { offset in
            let start = data.startIndex + offset
            return SlotKeyMoment.decode(Data(data[start..<start + SlotKeyMoment.size]))
        }
    }
}
