import AuthenticationServices
import VitalStreamKit

/// Shows one `ASAuthorizationController` sheet and returns the credential it produced. While a sheet is up, another
/// request is refused rather than queued.
@MainActor
final class AuthorizationRunner: NSObject, ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding {
    private struct Pending {
        let controller: ASAuthorizationController
        let reply: CheckedContinuation<any ASAuthorizationCredential, any Error>
    }

    private var pending: Pending?

    func run(_ request: ASAuthorizationRequest) async throws -> any ASAuthorizationCredential {
        if pending != nil {
            throw LoginError.authorizationFailed
        }
        return try await withCheckedThrowingContinuation { reply in
            let controller = ASAuthorizationController(authorizationRequests: [request])
            controller.delegate = self
            controller.presentationContextProvider = self
            pending = Pending(controller: controller, reply: reply)
            controller.performRequests()
        }
    }

    func authorizationController(controller: ASAuthorizationController, didCompleteWithAuthorization authorization: ASAuthorization) {
        guard let reply = takePending() else {
            return
        }
        // The framework's credential goes to the one caller waiting on the main actor.
        nonisolated(unsafe) let credential = authorization.credential
        reply.resume(returning: credential)
    }

    func authorizationController(controller: ASAuthorizationController, didCompleteWithError error: any Error) {
        takePending()?.resume(throwing: error)
    }

    func presentationAnchor(for controller: ASAuthorizationController) -> ASPresentationAnchor {
        PresentationAnchor.current
    }

    private func takePending() -> CheckedContinuation<any ASAuthorizationCredential, any Error>? {
        defer { pending = nil }
        return pending?.reply
    }
}
