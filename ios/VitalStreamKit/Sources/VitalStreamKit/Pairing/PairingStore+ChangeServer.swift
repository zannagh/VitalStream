extension PairingStore {
    /// Pairing with another server starts from scratch. After the owner authenticates, the phone asks the old server to
    /// unpair it, deletes its key, secrets and pins, and goes back to the first screen.
    public func changeServer() async {
        guard case .paired = state, !isWorking else {
            return
        }
        isWorking = true
        notice = nil
        defer { isWorking = false }
        guard await owner.authenticate(reason: PairingTexts.ownerReason) else {
            return
        }
        let warning: String?
        switch await unpairFromServer() {
        case .refused:
            notice = PairingTexts.unpairRefused
            return
        case .done:
            warning = nil
        case .notTold:
            warning = PairingTexts.oldServerNotTold
        }
        guard (try? credentials.wipe()) != nil else {
            notice = PairingTexts.notDeleted
            return
        }
        startNewStep()
        show(.enterServer, notice: warning)
    }

    private enum Unpairing {
        /// The server unpaired the phone, or did not know it any more.
        case done
        /// The server keeps the phone (409): it may be the last one that can cancel a pending reset.
        case refused
        /// The server could not be reached or answered something else; the phone is unpaired here all the same.
        case notTold
    }

    private func unpairFromServer() async -> Unpairing {
        do {
            try await deviceSession.send("sync/v1/device", method: "DELETE")
            return .done
        } catch DeviceSessionError.unpaired, DeviceSessionError.notPaired {
            return .done
        } catch DeviceSessionError.conflict, APIError.status(409) {
            return .refused
        } catch {
            return .notTold
        }
    }
}
