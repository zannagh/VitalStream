import Foundation

/// A 32-byte fingerprint as eight words of the EFF large wordlist, so two screens can be compared by eye: word `i` is
/// number `UInt32(big-endian bytes 4i..<4i+4) mod 7776`. The bundled list is a byte-for-byte copy of the one the
/// server embeds.
public enum FingerprintWords {
    static let listSize = 7776
    private static let list: [String] = load()

    public static func words(for fingerprint: Data) throws -> [String] {
        guard fingerprint.count == 32 else {
            throw VS1Error.unacceptableKey
        }
        let bytes = [UInt8](fingerprint)
        return stride(from: 0, to: bytes.count, by: 4).map { start in
            let value = bytes[start..<start + 4].reduce(UInt32(0)) { $0 << 8 | UInt32($1) }
            return list[Int(value % UInt32(listSize))]
        }
    }

    static var bundledFile: URL? {
        Bundle.module.url(forResource: "eff-large-wordlist", withExtension: "txt")
    }

    private static func load() -> [String] {
        guard let url = bundledFile, let text = try? String(contentsOf: url, encoding: .utf8) else {
            preconditionFailure("The wordlist is missing from the bundle.")
        }
        let words = text.split(whereSeparator: \.isWhitespace).map(String.init)
        precondition(words.count == listSize, "The wordlist is damaged.")
        return words
    }
}
