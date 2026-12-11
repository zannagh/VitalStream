import Foundation

extension PairingStore {
    /// The person answered "Is this your server?" for a setup QR with yes: the phone enrols as the account's first phone
    /// and pins the queue-signing key. The setup itself (`phoneSetupFlow`) follows.
    public func confirmSetup() async {
        guard case .confirmSetup(let proposal) = state, !isWorking else {
            return
        }
        notice = nil
        isWorking = true
        state = .enrollingSetup(proposal)
        defer { isWorking = false }
        do {
            let enroller = DeviceEnroller(store: credentials, session: session, now: now)
            state = .settingUp(try await enroller.enroll(proposal.offer, as: device))
            mayBeEnrolled = false
        } catch {
            settle(PairingTexts.setupEnrollment(error), back: .confirmSetup(proposal))
        }
    }

    /// The account's keys and first manifest, for the phone enrolled with a setup QR.
    public func phoneSetupFlow(record: PairingRecord) -> PhoneSetupFlow {
        PhoneSetupFlow(device: deviceSession, record: record, now: now)
    }

    /// The server stored the phone's first manifest (`PhoneSetupFlow.finish`, or `settleUnfinished` after a restart):
    /// the pairing no longer waits for the setup, and the phone syncs under its own keys.
    public func setupFinished() {
        guard case .settingUp(let record) = state else {
            return
        }
        let done = record.setupDone()
        do {
            try credentials.save(try JSONEncoder().encode(done), in: .pairing)
        } catch {
            notice = PairingTexts.setupNotStored
            return
        }
        show(.paired(done), notice: PairingTexts.setupDone)
    }

    /// The person gives up a setup before its first manifest was stored: the pairing is deleted on this iPhone only. The
    /// server is not told and keeps the enrolled phone; it unpairs it only when the setup page shows a new setup QR an
    /// hour or more after that phone enrolled, so a new code scanned sooner is refused.
    public func abandonSetup() {
        guard case .settingUp = state, !isWorking else {
            return
        }
        guard (try? credentials.wipe()) != nil else {
            notice = PairingTexts.notDeleted
            return
        }
        startNewStep()
        show(.enterServer, notice: PairingTexts.setupAbandoned)
    }

    /// After a failed enrolment with a setup or recovery QR: back to the first screen for a new code, or to `back` to
    /// try the same one again.
    func settle(_ outcome: (startOver: Bool, mayBeEnrolled: Bool, text: String), back: PairingState) {
        if outcome.mayBeEnrolled {
            mayBeEnrolled = true
        }
        if outcome.startOver {
            show(.enterServer, notice: outcome.text)
            mayBeEnrolled = false
        } else {
            show(back, notice: outcome.text)
        }
    }
}
