import Foundation

/// What the platform returns from a passkey sign-in.
public struct PasskeyAssertion: Sendable {
    public let credentialId: Data
    public let authenticatorData: Data
    public let clientDataJSON: Data
    public let signature: Data
    public let userHandle: Data

    public init(credentialId: Data, authenticatorData: Data, clientDataJSON: Data, signature: Data, userHandle: Data) {
        self.credentialId = credentialId
        self.authenticatorData = authenticatorData
        self.clientDataJSON = clientDataJSON
        self.signature = signature
        self.userHandle = userHandle
    }
}
