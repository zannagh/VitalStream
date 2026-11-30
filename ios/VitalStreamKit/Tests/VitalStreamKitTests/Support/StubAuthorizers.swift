import Foundation
@testable import VitalStreamKit

/// Stands in for Apple's sheet, the passkey sheet and device-owner authentication.
@MainActor
final class StubAuthorizers: AppleAuthorizing, PasskeyAuthorizing, OwnerAuthenticating {
    var appleError: LoginError?
    var ownerAllows = true
    private(set) var appleNonces: [String] = []
    private(set) var relyingParties: [String] = []
    private(set) var ownerPrompts = 0

    func identityToken(nonce: String) async throws -> String {
        appleNonces.append(nonce)
        if let appleError {
            throw appleError
        }
        return "apple-token"
    }

    func assertion(relyingParty: String, challenge: Data) async throws -> PasskeyAssertion {
        relyingParties.append(relyingParty)
        return PasskeyAssertion(
            credentialId: Data([1]),
            authenticatorData: Data([2]),
            clientDataJSON: challenge,
            signature: Data([3]),
            userHandle: Data([4])
        )
    }

    func authenticate(reason: String) async -> Bool {
        ownerPrompts += 1
        return ownerAllows
    }
}
