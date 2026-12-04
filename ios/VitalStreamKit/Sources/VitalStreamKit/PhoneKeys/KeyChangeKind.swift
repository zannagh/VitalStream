import Foundation

/// How a phone-signed manifest relates to the one before it. The numbers are signed.
public enum KeyChangeKind: Int64, Sendable {
    /// Same identity key and key epoch.
    case none = 0
    /// The first manifest of an account whose keys a phone made.
    case genesis = 1
    /// A phone takes over from keys the server made; the old identity key signs as well.
    case handover = 2
    /// A routine change of every key; the old identity key signs as well.
    case rotation = 3
    /// A change of every key because one may have leaked, or after recovery.
    case rotationForCause = 4
    /// Same content as the manifest before, with a corrected time. Always needs the owner.
    case timeCorrection = 5
}
