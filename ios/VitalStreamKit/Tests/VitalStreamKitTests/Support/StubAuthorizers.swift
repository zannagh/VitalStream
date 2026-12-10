import Foundation
@testable import VitalStreamKit

/// Stands in for Apple's sheet, the passkey sheet and device-owner authentication.
@MainActor
final class StubAuthorizers: AppleAuthorizing, PasskeyAuthorizing, OwnerAuthenticating {
    var appleError: LoginError?
    var ownerAllows = true
    /// Holds Apple's sheet open until `releaseApple()`, so a test can act while it is up.
    var holdApple = false
    private(set) var appleIsUp = false
    private var appleRelease: CheckedContinuation<Void, Never>?
    private(set) var appleNonces: [String] = []
    private(set) var relyingParties: [String] = []
    private(set) var ownerPrompts = 0

    func identityToken(nonce: String) async throws -> String {
        appleNonces.append(nonce)
        if holdApple {
            appleIsUp = true
            await withCheckedContinuation { appleRelease = $0 }
        }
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

    func releaseApple() {
        appleRelease?.resume()
        appleRelease = nil
    }

    func authenticate(reason: String) async -> Bool {
        ownerPrompts += 1
        return ownerAllows
    }
}
