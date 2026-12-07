import Foundation

/// A key sealed under the new root key, as the move's upload names it (`key-seal`).
public struct PhoneMoveSeal: Codable, Equatable, Sendable {
    public let target: String
    public let groupEpoch: Int64
    public let publicKey: Data
    public let sealed: Data
}
