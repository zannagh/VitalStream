import Foundation

/// A thin reader over `JSONSerialization` output for vector files. A missing or mistyped field fails the test with
/// `VectorError` instead of crashing.
struct JSON: @unchecked Sendable {
    let value: Any?

    init(_ value: Any?) {
        self.value = value
    }

    subscript(key: String) -> JSON {
        JSON((value as? [String: Any])?[key])
    }

    var isNull: Bool {
        value == nil || value is NSNull
    }

    var array: [JSON] {
        get throws {
            guard let items = value as? [Any] else {
                throw VectorError.missing
            }
            return items.map(JSON.init)
        }
    }

    var keys: [String] {
        ((value as? [String: Any])?.keys).map(Array.init) ?? []
    }

    var string: String {
        get throws {
            guard let text = value as? String else {
                throw VectorError.missing
            }
            return text
        }
    }

    /// Bytes from a hex string.
    var hex: Data {
        get throws {
            guard let data = Data(hex: try string) else {
                throw VectorError.badHex
            }
            return data
        }
    }

    var uuid: UUID {
        get throws {
            guard let uuid = UUID(uuidString: try string) else {
                throw VectorError.missing
            }
            return uuid
        }
    }

    /// A JSON number.
    var double: Double {
        get throws {
            // A zero bridges to Bool too; only CoreFoundation's own boolean is one.
            guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else {
                throw VectorError.missing
            }
            return number.doubleValue
        }
    }

    /// An int64 given as a decimal string or a JSON number.
    var int64: Int64 {
        get throws {
            if let number = value as? NSNumber, !(value is String) {
                return number.int64Value
            }
            guard let parsed = Int64(try string) else {
                throw VectorError.missing
            }
            return parsed
        }
    }

    var bool: Bool {
        get throws {
            guard let flag = value as? Bool else {
                throw VectorError.missing
            }
            return flag
        }
    }
}
