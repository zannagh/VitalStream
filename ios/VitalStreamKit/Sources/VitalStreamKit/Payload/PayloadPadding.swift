import Foundation

/// Pads sample payloads to 64-byte buckets, ISO/IEC 7816-4 style: the payload, one 0x80 marker, then zeros. A payload
/// of n bytes always gains at least the marker, so 64 bytes pad to 128. On open the padded length must be a positive
/// multiple of 64 and the marker must sit in the last 64 bytes.
public enum PayloadPadding {
    public static let bucketSize = 64
    static let marker: UInt8 = 0x80

    public static func paddedLength(for length: Int) -> Int {
        (length / bucketSize + 1) * bucketSize
    }

    public static func pad(_ payload: Data) -> Data {
        var padded = payload
        padded.append(marker)
        padded.append(Data(count: paddedLength(for: payload.count) - payload.count - 1))
        return padded
    }

    public static func unpad(_ padded: Data) throws -> Data {
        let bytes = Array(padded)
        guard !bytes.isEmpty, bytes.count % bucketSize == 0 else {
            throw VS1Error.invalidPadding
        }
        var index = bytes.count - 1
        while index >= bytes.count - bucketSize {
            if bytes[index] == marker {
                return Data(bytes[..<index])
            }
            guard bytes[index] == 0 else {
                break
            }
            index -= 1
        }
        throw VS1Error.invalidPadding
    }
}
