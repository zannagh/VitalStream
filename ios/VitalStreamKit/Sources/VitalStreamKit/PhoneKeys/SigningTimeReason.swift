import Foundation

/// Why the owner is asked whether the phone's date is right. The raw values are those of the shared test vectors.
public enum SigningTimeReason: String, Equatable, Sendable {
    /// There is no earlier manifest to compare with.
    case noLast = "no_last"
    /// The last manifest is more than 30 days old.
    case longAgo = "long_ago"
    /// The server gave no usable time.
    case serverMissing = "server_missing"
    /// The server's time differs by more than 10 minutes.
    case serverDiffers = "server_differs"
}
