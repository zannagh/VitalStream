import Foundation

extension PairingStore {
    /// Whether a step of the recovery runs now (a look, a send, a cancel). Leaving is refused meanwhile.
    public var isRecoveryBusy: Bool {
        recoveryTurns.isTaken
    }

    /// A new question starts without the last one's problem.
    public func clearNotice() {
        notice = nil
    }

    /// The owner gives the recovery up before anything was sent: this iPhone forgets that it may recover the account. The
    /// server ends it on its own a week after it was added, or when the owner removes it on the web. Refused, with the
    /// reason as `notice`, while a step runs and unless `RecoveryLeaveCase` is `nothingSent` at this moment.
    @discardableResult
    public func leaveRecovery(slotFolder: URL, protectedDataAvailable: Bool) -> Bool {
        leaveRecovery { _ in recoveryLeaveCase(slotFolder: slotFolder, protectedDataAvailable: protectedDataAvailable) }
    }

    /// What leaving the recovery would mean now; asks no server.
    public func recoveryLeaveCase(slotFolder: URL, protectedDataAvailable: Bool) -> RecoveryLeaveCase {
        guard case .recovering(let record) = state else {
            return .unavailable
        }
        return RecoveryLeaveCase.decide(record, protectedDataAvailable: protectedDataAvailable) {
            try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        }
    }

    func leaveRecovery(deciding leaveCase: (PairingRecord) -> RecoveryLeaveCase) -> Bool {
        guard case .recovering(let record) = state else {
            return false
        }
        guard !isRecoveryBusy else {
            notice = PairingTexts.recoveryBusy
            return false
        }
        switch leaveCase(record) {
        case .nothingSent:
            break
        case .possiblySent:
            notice = PairingTexts.recoveryMayHoldKeys(record.server.host)
            return false
        case .unavailable:
            notice = PairingTexts.recoveryStoreLocked
            return false
        }
        guard (try? credentials.wipe()) != nil else {
            notice = PairingTexts.notDeleted
            return false
        }
        startNewStep()
        show(.enterServer)
        return true
    }
}
