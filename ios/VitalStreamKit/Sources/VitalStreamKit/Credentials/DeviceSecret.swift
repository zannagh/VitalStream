import CryptoKit
import Foundation

/// A device secret: 32 random bytes the phone makes itself. The server only ever sees its SHA-256 when it is proposed,
/// and the secret itself inside the credential `vsd_<device id>_<secret>`. It never prints itself.
public struct DeviceSecret: Equatable, Sendable, CustomStringConvertible, CustomDebugStringConvertible {
    public static let size = 32

    public let bytes: Data

    public var description: String { "DeviceSecret" }
    public var debugDescription: String { description }

    public init?(bytes: Data) {
        guard bytes.count == Self.size else {
            return nil
        }
        self.bytes = bytes
    }

    public static func random() -> DeviceSecret {
        let key = SymmetricKey(size: .bits256)
        return DeviceSecret(unchecked: key.withUnsafeBytes { Data($0) })
    }

    private init(unchecked bytes: Data) {
        self.bytes = bytes
    }

    public var hash: Data {
        Data(SHA256.hash(data: bytes))
    }

    public func credential(deviceId: UUID) -> String {
        let id = deviceId.uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        return "vsd_\(id)_\(Base64URL.encode(bytes))"
    }
}
