import Foundation

/// Proof that the server holds no manifest for an account: the only way to start a slot for a new account. A phone that
/// lost its folder must not sign a second genesis for an account that already has manifests.
///
/// Nothing can build it yet. No HTTP status is proof: 409 also answers a device-secret conflict on any sync request, and
/// the server answers "no manifest" before its anchor check. The server will later send a signed "no manifest" answer that
/// also checks its anchors; only that answer, verified, will make this proof. The recovery path for a lost slot comes later.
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
