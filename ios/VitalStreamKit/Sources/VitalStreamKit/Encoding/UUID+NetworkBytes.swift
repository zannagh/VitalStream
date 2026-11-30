import Foundation

extension UUID {
    /// The 16 bytes in RFC 9562 network order (the order of the hex digits in the text form).
    public var networkBytes: Data {
        withUnsafeBytes(of: uuid) { Data($0) }
    }

    /// A UUID from its 16 bytes in network order; nil for any other length.
    public init?(networkBytes: Data) {
        guard networkBytes.count == 16 else {
            return nil
        }
        let b = Array(networkBytes)
        self.init(uuid: (b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7],
                         b[8], b[9], b[10], b[11], b[12], b[13], b[14], b[15]))
    }
}
