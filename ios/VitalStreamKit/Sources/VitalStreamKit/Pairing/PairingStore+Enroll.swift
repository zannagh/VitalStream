extension PairingStore {
    /// The person answered "Is this your server?" with yes: the phone enrolls and pins both fingerprints.
    public func confirmPairing() async {
        guard case .confirmPairing(let proposal) = state, !isWorking else {
            return
        }
        notice = nil
        isWorking = true
        state = .enrolling(proposal)
        defer {
            isWorking = false
        }
        let enroller = DeviceEnroller(store: credentials, session: session, now: now)
        do {
            state = .paired(try await enroller.enroll(proposal.offer, as: device))
        } catch .codeRefused {
            fail("The pairing code was not accepted. It works once, for 10 minutes. Get a new one.")
        } catch .tooManyDevices {
            fail("The account has the most phones it may have. Unpair one on the server's web page.")
        } catch .storage {
            retry(proposal, "The keys could not be stored on this iPhone.")
        } catch .rateLimited {
            retry(proposal, "The server asks to wait. Try again in a moment.")
        } catch {
            retry(proposal, "Could not reach the server. Try again; the same code is used.")
        }
    }

    private func fail(_ message: String) {
        state = .enterServer
        notice = message
    }

    private func retry(_ proposal: PairingProposal, _ message: String) {
        state = .confirmPairing(proposal)
        notice = message
    }
}
