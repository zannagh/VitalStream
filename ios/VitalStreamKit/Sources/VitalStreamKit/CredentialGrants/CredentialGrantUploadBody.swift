import Foundation

/// The body of `POST /sync/v1/credential-grants`: the signed grant and one wrap per group.
struct CredentialGrantUploadBody: Encodable {
    let credentialId: UUID
    let grant: Data
    let wraps: [BrowserGrantWrap]
}
