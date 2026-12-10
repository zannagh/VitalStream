import Foundation

/// The body of `POST /sync/v1/setup/complete` (`docs/phone-keys.md`, setup step 6): the signed genesis (change 1), every
/// key sealed under the new root key, and the root key sealed under the recovery code with the code's verifier. The
/// same pieces as the move's completion, without a move.
public struct PhoneSetupCompletion: Encodable, Sendable {
    public let manifest: Data
    public let seals: [PhoneMoveSeal]
    public let recovery: PhoneMoveRecovery
}
