import Foundation

extension Data {
    /// Overwrites every byte of this buffer with zero, for plaintext that should not outlive its use. Best effort: it
    /// clears this storage, not copies Swift or a framework made earlier.
    mutating func wipe() {
        resetBytes(in: startIndex..<endIndex)
    }
}
