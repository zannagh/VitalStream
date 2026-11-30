extension PairingStore {
    /// Changing the server is a full re-pairing: after device-owner authentication the phone unpairs itself from the
    /// old server, deletes its key, secrets and pins, and starts over.
    public func changeServer() async {
        guard case .paired = state, !isWorking else {
            return
        }
        isWorking = true
        notice = nil
        defer {
            isWorking = false
        }
        guard await owner.authenticate(reason: "Unpair this iPhone to pair it with another server.") else {
            return
        }
        var warning: String?
        do {
            try await deviceSession.send("sync/v1/device", method: "DELETE")
        } catch DeviceSessionError.unpaired, DeviceSessionError.notPaired {
            // The old server no longer knows this phone.
        } catch DeviceSessionError.conflict, APIError.status(409) {
            notice = "The server refused to unpair this iPhone (it may be the last one able to cancel a pending "
                + "reset). Check the server's web page and unpair it there, then try again."
            return
        } catch {
            warning = "The old server could not be told. Unpair this iPhone on its web page."
        }
        do {
            try credentials.wipe()
        } catch {
            notice = "The pairing could not be deleted from this iPhone. Try again."
            return
        }
        generation += 1
        state = .enterServer
        notice = warning
    }
}
