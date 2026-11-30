import Foundation

/// Crockford base32 (alphabet 0-9 A-Z without I L O U), as the server writes recovery codes.
enum CrockfordBase32 {
    static let alphabet = Array("0123456789ABCDEFGHJKMNPQRSTVWXYZ".utf8)

    static func encode(_ data: Data) -> String {
        var output: [UInt8] = []
        var accumulator = 0
        var bitCount = 0
        for byte in data {
            accumulator = (accumulator << 8 | Int(byte)) & 0xFFF
            bitCount += 8
            while bitCount >= 5 {
                bitCount -= 5
                output.append(alphabet[(accumulator >> bitCount) & 31])
            }
        }
        return String(decoding: output, as: UTF8.self)
    }

    /// Exactly `byteCount` bytes, or nil for a wrong length, leftover bits or any character outside the alphabet.
    static func decode(_ text: String, byteCount: Int) -> Data? {
        var output = Data()
        var accumulator = 0
        var bitCount = 0
        for scalar in text.unicodeScalars where scalar != "-" && scalar != " " {
            guard let digit = digit(scalar), output.count < byteCount else {
                return nil
            }
            accumulator = (accumulator << 5 | digit) & 0xFFF
            bitCount += 5
            if bitCount >= 8 {
                bitCount -= 8
                output.append(UInt8((accumulator >> bitCount) & 0xff))
            }
        }
        return output.count == byteCount && bitCount == 0 ? output : nil
    }

    private static func digit(_ scalar: Unicode.Scalar) -> Int? {
        guard scalar.isASCII else {
            return nil
        }
        var value = UInt8(scalar.value)
        if value >= UInt8(ascii: "a") && value <= UInt8(ascii: "z") {
            value -= 32
        }
        switch value {
        case UInt8(ascii: "I"), UInt8(ascii: "L"):
            return 1
        case UInt8(ascii: "O"):
            return 0
        default:
            return alphabet.firstIndex(of: value)
        }
    }
}
