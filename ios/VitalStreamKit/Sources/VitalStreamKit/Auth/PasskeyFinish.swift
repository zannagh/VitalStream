/// The body of `POST /auth/login`, in the shape a browser's WebAuthn answer has.
struct PasskeyFinish: Encodable {
    struct Response: Encodable {
        let authenticatorData: String
        let clientDataJSON: String
        let signature: String
        let userHandle: String
    }

    struct Credential: Encodable {
        let id: String
        let rawId: String
        let type = "public-key"
        let response: Response
        let clientExtensionResults: [String: Bool] = [:]
    }

    let ceremony: String
    let credential: Credential

    init(ceremony: String, assertion: PasskeyAssertion) {
        let id = Base64URL.encode(assertion.credentialId)
        self.ceremony = ceremony
        credential = Credential(
            id: id,
            rawId: id,
            response: Response(
                authenticatorData: Base64URL.encode(assertion.authenticatorData),
                clientDataJSON: Base64URL.encode(assertion.clientDataJSON),
                signature: Base64URL.encode(assertion.signature),
                userHandle: Base64URL.encode(assertion.userHandle)
            )
        )
    }
}
