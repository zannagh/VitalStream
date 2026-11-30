import Foundation

/// Builds the VS1 canonical encoding `canon(…)` used for AEAD associated data, KDF info and signed messages: each field
/// is a 16-bit big-endian length followed by its bytes, so two different field lists never encode to the same bytes.
///
/// Field encodings match the server: text is UTF-8 without normalization, identifiers (types, groups, kinds) are
/// non-empty printable ASCII without spaces, UUIDs are their 16 bytes in RFC 9562 network order, integers are signed
/// 64-bit big-endian.
public struct CanonWriter: Sendable {
    /// The largest field length the 16-bit length prefix can express.
    public static let maxFieldLength = Int(UInt16.max)

    public private(set) var bytes = Data()

    public init() {}

    /// Appends raw bytes as one field.
    public mutating func add(_ field: Data) throws {
        guard field.count <= Self.maxFieldLength else {
            throw VS1Error.invalidField
        }
        bytes.append(UInt8(field.count >> 8))
        bytes.append(UInt8(field.count & 0xff))
        bytes.append(field)
    }

    /// Appends the UTF-8 bytes of `text`. Swift strings are always valid Unicode, so the encoding cannot fail.
    public mutating func add(_ text: String) throws {
        try add(Data(text.utf8))
    }

    /// Appends a non-empty identifier of printable ASCII (0x21 to 0x7E), such as a sample type or a group.
    public mutating func addASCII(_ identifier: String) throws {
        let utf8 = Array(identifier.utf8)
        guard !utf8.isEmpty, utf8.allSatisfy({ $0 >= 0x21 && $0 <= 0x7e }) else {
            throw VS1Error.invalidField
        }
        try add(Data(utf8))
    }

    /// Appends a UUID as its 16 bytes in network order.
    public mutating func add(_ uuid: UUID) throws {
        try add(uuid.networkBytes)
    }

    /// Appends a signed 64-bit integer, big-endian.
    public mutating func add(_ value: Int64) throws {
        var bigEndian = value.bigEndian
        try add(Data(bytes: &bigEndian, count: MemoryLayout<Int64>.size))
    }

    /// Runs `build` on a new writer and returns the encoded bytes.
    public static func encode(_ build: (inout CanonWriter) throws -> Void) throws -> Data {
        var writer = CanonWriter()
        try build(&writer)
        return writer.bytes
    }
}
