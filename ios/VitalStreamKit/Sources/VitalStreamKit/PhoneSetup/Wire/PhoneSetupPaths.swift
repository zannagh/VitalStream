import Foundation

/// The server's setup endpoints, in one place with the bodies beside them (`PhoneSetupCompletion`,
/// `PhoneSetupManifestAnswer`), so the wire is easy to adjust. The enrolment's body is the pairing's (`DeviceEnroller`).
enum PhoneSetupPaths {
    /// `POST`: `{code, publicKey, secretHash, model, osVersion}` → `{deviceId, expiresAt}`; 403 for a refused code, 404
    /// while the server does not offer setup by phone.
    static let enrol = "sync/v1/setup/enrol"
    /// `POST` `PhoneSetupCompletion`: the genesis with its seals. Any 2xx means stored; the body is not read.
    static let complete = "sync/v1/setup/complete"

    /// `GET`: the account's newest phone manifest, or the signed "no manifest" (`NoServerManifest`) for `challenge`.
    static func manifest(challenge: Data) -> String {
        "sync/v1/phone-manifest?challenge=" + Base64URL.encode(challenge)
    }
}
