import Foundation

/// The server's answer that it holds no manifest for an account: the only way to start a slot for a new account. On a new
/// or restored phone whose account already has manifests, the server sends the manifest instead, so the phone cannot sign
/// a second genesis and fork the account. That case needs the recovery path, which comes later.
struct NoServerManifest: Equatable, Sendable {
    /// The status of `GET /sync/v1/manifest` when the account has no manifest ("no keys set up yet").
    static let status = 409

    let userId: UUID

    /// `status` is the HTTP status the server answered to `GET /sync/v1/manifest` for `userId`, signed in as that account.
    init?(userId: UUID, manifestStatus status: Int) {
        guard status == Self.status else {
            return nil
        }
        self.userId = userId
    }
}
