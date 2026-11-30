import Foundation

/// Reads a VS1 canonical encoding. Every malformed input (a length running past the end, a field of the wrong size,
/// bytes left over) throws `VS1Error.malformedEncoding`.
public struct CanonReader: Sendable {
    private let bytes: [UInt8]
    private var offset = 0

    public init(_ encoded: Data) {
        bytes = Array(encoded)
    }

    public var isAtEnd: Bool {
        offset == bytes.count
    }

    public mutating func readField() throws -> Data {
        guard bytes.count - offset >= 2 else {
            throw VS1Error.malformedEncoding
        }
        let length = Int(bytes[offset]) << 8 | Int(bytes[offset + 1])
        guard bytes.count - offset - 2 >= length else {
            throw VS1Error.malformedEncoding
        }
        let start = offset + 2
        offset = start + length
        return Data(bytes[start..<offset])
    }

    public mutating func readField(length expected: Int) throws -> Data {
        let field = try readField()
        guard field.count == expected else {
            throw VS1Error.malformedEncoding
        }
        return field
    }

    public mutating func readInt64() throws -> Int64 {
        let field = try readField(length: 8)
        return field.reduce(Int64(0)) { ($0 << 8) | Int64($1) }
    }

    public mutating func readUUID() throws -> UUID {
        guard let uuid = UUID(networkBytes: try readField(length: 16)) else {
            throw VS1Error.malformedEncoding
        }
        return uuid
    }

    /// Reads a non-empty identifier of printable ASCII.
    public mutating func readASCII() throws -> String {
        let field = try readField()
        guard !field.isEmpty, field.allSatisfy({ $0 >= 0x21 && $0 <= 0x7e }) else {
            throw VS1Error.malformedEncoding
        }
        return String(decoding: field, as: UTF8.self)
    }

    /// Reads a field that must hold exactly `expected` in UTF-8.
    public mutating func expect(_ expected: String) throws {
        guard try readField() == Data(expected.utf8) else {
            throw VS1Error.malformedEncoding
        }
    }

    public func ensureEnd() throws {
        guard isAtEnd else {
            throw VS1Error.malformedEncoding
        }
    }
}
