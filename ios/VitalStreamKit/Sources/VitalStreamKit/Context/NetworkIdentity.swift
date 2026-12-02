import CryptoKit
import Foundation

/// How a Wi-Fi network appears in a device event. A name is used only when the owner turned that on for this iPhone;
/// otherwise a hash of whatever identifies the network, keyed with a secret held on this iPhone only, so the same
/// network always gets the same id and nobody can look a name up from it.
public struct NetworkIdentity: Equatable, Sendable {
    public let value: String
    public let isName: Bool

    /// `name` needs the Access Wi-Fi Information entitlement; without it the caller passes the best stable `fallback`
    /// it has (or nothing). Nil when there is nothing to identify the network by.
    public static func make(name: String?, fallback: String?, nameAllowed: Bool, secret: Data) -> NetworkIdentity? {
        if nameAllowed, let name, !name.isEmpty {
            return NetworkIdentity(value: String(name.prefix(64)), isName: true)
        }
        guard let basis = name.flatMap({ $0.isEmpty ? nil : "n:" + $0 }) ?? fallback.map({ "f:" + $0 }) else {
            return nil
        }
        let mac = HMAC<SHA256>.authenticationCode(for: Data(basis.utf8), using: SymmetricKey(data: secret))
        return NetworkIdentity(value: Data(mac).prefix(6).map { String(format: "%02x", $0) }.joined(), isName: false)
    }
}
