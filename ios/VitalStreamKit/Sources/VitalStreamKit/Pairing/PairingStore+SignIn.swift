import Foundation

extension PairingStore {
    public func signInWithApple() async {
        let apple = apple
        await signIn { try await $0.signInWithApple(apple) }
    }

    public func signInWithPasskey() async {
        let passkeys = passkeys
        await signIn { try await $0.signInWithPasskey(passkeys) }
    }

    // Signing in only says which account this is; right after it, this app becomes the account's recovery device.
    private func signIn(_ attempt: (AccountLogin) async throws -> Void) async {
        guard case .signIn = state, !isWorking, let login else {
            return
        }
        let started = begin()
        defer { finish(started) }
        do {
            try await attempt(login)
        } catch {
            if started == step {
                notice = Self.text(for: error)
            }
            return
        }
        guard started == step else {
            // The person left while the system sheet was up: the session it opened is not wanted.
            await login.end()
            return
        }
        await becomeRecoveryDevice(login, started: started)
    }

    // Work of a step the person left is not theirs to end: a later step may be working already.
    private func finish(_ started: UUID) {
        if started == step {
            isWorking = false
        }
    }

    // Nil for a sign-in the person cancelled.
    private static func text(for error: any Error) -> String? {
        ((error as? LoginError) ?? .authorizationFailed).message
    }
}
