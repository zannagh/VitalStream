/// A Keychain call answered this `OSStatus` instead of success.
public struct CredentialStoreError: Error, Equatable, Sendable {
    public let status: Int32

    public init(status: Int32) {
        self.status = status
    }
}
