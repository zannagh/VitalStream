extension PairingStore {
    /// The person answered "Is this your server?" with yes: the phone enrolls and pins both fingerprints.
    public func confirmPairing() async {
        guard case .confirmPairing(let proposal) = state, !isWorking else {
            return
        }
        notice = nil
        isWorking = true
        state = .enrolling(proposal)
        defer { isWorking = false }
        do {
            state = .paired(try await DeviceEnroller(store: credentials, session: session, now: now).enroll(proposal.offer, as: device))
            mayBeEnrolled = false
        } catch {
            handle(error, of: proposal)
        }
    }

    private func handle(_ error: EnrollmentError, of proposal: PairingProposal) {
        let outcome = PairingTexts.enrollment(error)
        if outcome.mayBeEnrolled {
            mayBeEnrolled = true
        }
        // Whenever the server may have the phone, the person is told how to find and unpair it.
        let text = mayBeEnrolled && (outcome.startOver || outcome.mayBeEnrolled)
            ? outcome.text + " " + PairingTexts.unknownPhone
            : outcome.text
        if outcome.startOver {
            show(.enterServer, notice: text)
            mayBeEnrolled = false
        } else {
            show(.confirmPairing(proposal), notice: text)
        }
    }
}
