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

    /// Unlocks with the passphrase and gets the pairing offer back. The passphrase is used for this request only.
    public func submit(passphrase: String) async {
        guard case .passphrase(let server) = state, !isWorking, !passphrase.isEmpty, let login else {
            return
        }
        let started = begin()
        defer { finish(started) }
        do {
            let offer = try await login.pairingOffer(passphrase: passphrase, now: now())
            guard started == step else {
                return
            }
            let proposal = try PairingProposal(offer: offer)
            self.login = nil
            state = .confirmPairing(proposal)
        } catch {
            guard started == step else {
                return
            }
            if (error as? LoginError) == .sessionEnded {
                state = .signIn(server)
            }
            notice = Self.text(for: error)
        }
    }

    private func signIn(_ attempt: (AccountLogin) async throws -> Void) async {
        guard case .signIn(let server) = state, !isWorking, let login else {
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
        state = .passphrase(server)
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
