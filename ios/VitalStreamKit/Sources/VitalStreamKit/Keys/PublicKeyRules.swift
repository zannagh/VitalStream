import Foundation

/// Public-key checks that CryptoKit skips, written as explicit rules so the phone applies the same ones as the server.
/// A key is refused if its encoding is not canonical (the field element is at least 2^255 - 19, or, for X25519, the
/// unused top bit is set) or if it is a point of small order, from the same lists libsodium uses. Keys from a real key
/// generator never trip these rules.
public enum PublicKeyRules {
    /// 2^255 - 19, little-endian.
    static let fieldPrime: [UInt8] = [0xed] + [UInt8](repeating: 0xff, count: 30) + [0x7f]

    /// The y-coordinates (sign bit cleared) of the Edwards points of order 1, 2, 4 and 8.
    static let smallOrderEd25519: [[UInt8]] = [
        "0000000000000000000000000000000000000000000000000000000000000000",
        "0100000000000000000000000000000000000000000000000000000000000000",
        "ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f",
        "26e8958fc2b227b045c3f489f2ef98f0d5dfac05d3c63339b13802886d53fc05",
        "c7176a703d4dd84fba3c0b760d10670f2a2053fa2c39ccc64ec7fd7792ac037a",
    ].map(bytes(hex:))

    /// The u-coordinates of the Montgomery points of order 1, 2, 4 and 8.
    static let smallOrderX25519: [[UInt8]] = [
        "0000000000000000000000000000000000000000000000000000000000000000",
        "0100000000000000000000000000000000000000000000000000000000000000",
        "ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f",
        "e0eb7a7c3b41b8ae1656e3faf19fc46ada098deb9c32b1fd866205165f49b800",
        "5f9c95bca3508c24b1d0b1559c83ef5b04445cc4581c8e86d8224eddd09f1157",
    ].map(bytes(hex:))

    public static func isAcceptableEd25519(_ publicKey: Data) -> Bool {
        guard publicKey.count == 32 else {
            return false
        }
        var y = Array(publicKey)
        y[31] &= 0x7f
        return isLessThan(y, fieldPrime) && !smallOrderEd25519.contains(y)
    }

    public static func isAcceptableX25519(_ publicKey: Data) -> Bool {
        let u = Array(publicKey)
        return u.count == 32 && u[31] & 0x80 == 0 && isLessThan(u, fieldPrime) && !smallOrderX25519.contains(u)
    }

    /// Whether the little-endian number `a` is below `b` (same length). Used on public values only.
    static func isLessThan(_ a: [UInt8], _ b: [UInt8]) -> Bool {
        for index in stride(from: a.count - 1, through: 0, by: -1) where a[index] != b[index] {
            return a[index] < b[index]
        }
        return false
    }

    private static func bytes(hex: String) -> [UInt8] {
        var result: [UInt8] = []
        var index = hex.startIndex
        while index < hex.endIndex {
            let next = hex.index(index, offsetBy: 2)
            if let byte = UInt8(hex[index..<next], radix: 16) {
                result.append(byte)
            }
            index = next
        }
        return result
    }
}
