import Foundation

/// Comparisons whose running time depends only on the lengths, never on where the inputs differ.
public enum ConstantTime {
    /// Whether `a` and `b` hold the same bytes. Lengths are not secret: different lengths return false at once.
    public static func equals(_ a: Data, _ b: Data) -> Bool {
        guard a.count == b.count else {
            return false
        }
        var difference: UInt8 = 0
        for (x, y) in zip(a, b) {
            difference |= x ^ y
        }
        return difference == 0
    }
}
