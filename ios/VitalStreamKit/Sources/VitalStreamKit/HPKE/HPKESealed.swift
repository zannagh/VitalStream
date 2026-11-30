import Foundation

/// An HPKE ciphertext with its encapsulated key (`enc`), the two values the server stores and sends.
public struct HPKESealed: Equatable, Sendable {
    /// The sender's ephemeral X25519 public key, 32 bytes.
    public let encapsulatedKey: Data
    /// The AEAD ciphertext followed by its 16-byte tag.
    public let ciphertext: Data

    public init(encapsulatedKey: Data, ciphertext: Data) {
        self.encapsulatedKey = encapsulatedKey
        self.ciphertext = ciphertext
    }
}
