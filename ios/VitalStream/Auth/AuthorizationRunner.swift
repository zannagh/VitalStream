import AuthenticationServices
import VitalStreamKit

/// Runs one `ASAuthorizationController` request and hands back its credential. One sheet at a time.
@MainActor
final class AuthorizationRunner: NSObject, ASAuthorizationControllerDelegate,
    ASAuthorizationControllerPresentationContextProviding
{
    private var continuation: CheckedContinuation<any ASAuthorizationCredential, any Error>?
    private var controller: ASAuthorizationController?

    func run(_ request: ASAuthorizationRequest) async throws -> any ASAuthorizationCredential {
        guard continuation == nil else {
            throw LoginError.authorizationFailed
        }
        return try await withCheckedThrowingContinuation { continuation in
            self.continuation = continuation
            let controller = ASAuthorizationController(authorizationRequests: [request])
            controller.delegate = self
            controller.presentationContextProvider = self
            self.controller = controller
            controller.performRequests()
        }
    }

    func authorizationController(
        controller: ASAuthorizationController,
        didCompleteWithAuthorization authorization: ASAuthorization
    ) {
        finish(.success(authorization.credential))
    }

    func authorizationController(controller: ASAuthorizationController, didCompleteWithError error: any Error) {
        finish(.failure(error))
    }

    func presentationAnchor(for controller: ASAuthorizationController) -> ASPresentationAnchor {
        PresentationAnchor.current
    }

    private func finish(_ result: Result<any ASAuthorizationCredential, any Error>) {
        controller = nil
        let waiting = continuation
        continuation = nil
        switch result {
        case .success(let credential):
            // The framework's object is handed on once, from the main actor to the waiting main-actor caller.
            nonisolated(unsafe) let handed = credential
            waiting?.resume(returning: handed)
        case .failure(let error):
            waiting?.resume(throwing: error)
        }
    }
}
