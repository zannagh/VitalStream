import Foundation

/// A rotation made because a key may have leaked: both identity-key fingerprints, for the owner to compare.
public struct KeyChange: Equatable, Sendable {
    public let pinnedFingerprint: Data
    public let newFingerprint: Data

    public init(pinnedFingerprint: Data, newFingerprint: Data) {
        self.pinnedFingerprint = pinnedFingerprint
        self.newFingerprint = newFingerprint
    }
}
