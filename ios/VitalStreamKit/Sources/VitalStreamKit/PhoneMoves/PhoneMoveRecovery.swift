import Foundation

/// The new root key sealed under the recovery code (`recovery-seal`) and the code's verifier, as the move's upload names them.
public struct PhoneMoveRecovery: Codable, Equatable, Sendable {
    public let recoveryId: UUID
    public let sealed: Data
    public let verifier: Data
}
