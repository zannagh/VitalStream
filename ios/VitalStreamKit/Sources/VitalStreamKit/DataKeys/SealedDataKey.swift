import Foundation

/// A data key sealed to a group key, as uploaded with a batch: HPKE `enc`, the wrapped key and its commitment tag.
public struct SealedDataKey: Equatable, Sendable {
    public let encapsulatedKey: Data
    public let wrappedKey: Data
    public let commitTag: Data

    public init(encapsulatedKey: Data, wrappedKey: Data, commitTag: Data) {
        self.encapsulatedKey = encapsulatedKey
        self.wrappedKey = wrappedKey
        self.commitTag = commitTag
    }
}
