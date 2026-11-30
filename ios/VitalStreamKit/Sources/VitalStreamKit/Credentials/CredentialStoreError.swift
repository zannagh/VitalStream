/// A Keychain call failed with this `OSStatus`.
public struct CredentialStoreError: Error, Equatable, Sendable {
    public let status: Int32

    public init(status: Int32) {
        self.status = status
    }
}
