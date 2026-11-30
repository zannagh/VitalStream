extension PairingStore {
    public func signInWithApple() async {
        let apple = apple
        await signIn { try await $0.signInWithApple(apple) }
    }

    public func signInWithPasskey() async {
        let passkeys = passkeys
        await signIn { try await $0.signInWithPasskey(passkeys) }
    }

    /// Sends the passphrase to the unlock endpoint and receives the pairing offer. The passphrase is not kept.
    public func submit(passphrase: String) async {
        guard case .passphrase(let server) = state, !isWorking, !passphrase.isEmpty, let login else {
            return
        }
        let started = begin()
        do {
            let offer = try await login.pairingOffer(passphrase: passphrase, now: now())
            guard started == generation else {
                return
            }
            state = .confirmPairing(try PairingProposal(offer: offer))
            self.login = nil
        } catch {
            guard started == generation else {
                return
            }
            if error as? LoginError == .sessionEnded {
                state = .signIn(server)
            }
            show(error)
        }
        isWorking = false
    }

    private func signIn(_ attempt: (AccountLogin) async throws -> Void) async {
        guard case .signIn(let server) = state, !isWorking, let login else {
            return
        }
        let started = begin()
        do {
            try await attempt(login)
            guard started == generation else {
                // The person left while the sheet was open: the session that just began is not wanted.
                await login.end()
                return
            }
            state = .passphrase(server)
        } catch {
            guard started == generation else {
                return
            }
            show(error)
        }
        isWorking = false
    }

    func begin() -> Int {
        isWorking = true
        notice = nil
        return generation
    }

    private func show(_ error: any Error) {
        notice = ((error as? LoginError) ?? .authorizationFailed).message
    }
}
