import Foundation

/// Proof that the server holds no manifest for an account: the only way to start a slot for a new account. A phone that
/// lost its folder must not sign a second genesis for an account that already has manifests.
///
/// Nothing builds it yet. No HTTP status is proof: 409 also answers a device-secret conflict on any sync request. Only the
/// server's signed "no manifest" answer (`GET /sync/v1/phone-manifest`), verified with `NoManifestStatement`, will make
/// this proof. The recovery path for a lost slot comes later.
struct NoServerManifest: Equatable, Sendable {
    let userId: UUID

    private init(userId: UUID) {
        self.userId = userId
    }

    #if DEBUG
    /// For tests only; not built into a release app.
    init(testingOnly userId: UUID) {
        self.init(userId: userId)
    }
    #endif
}
