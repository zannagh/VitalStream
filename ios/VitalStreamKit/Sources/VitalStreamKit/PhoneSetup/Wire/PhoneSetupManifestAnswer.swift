import Foundation

/// The part of `GET /sync/v1/phone-manifest` the setup reads after a lost reply: the manifest the server stored, if any.
struct PhoneSetupManifestAnswer: Decodable {
    let manifest: Data?
}
