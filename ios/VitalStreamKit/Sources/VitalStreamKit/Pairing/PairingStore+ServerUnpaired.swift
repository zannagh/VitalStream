extension PairingStore {
    /// The server answered that it does not know this phone any more (it was unpaired there, for example while a
    /// reset was pending). Nothing is left to tell the server: the stored pairing goes and the person starts over.
    public func serverUnpairedThisPhone() {
        guard case .paired = state else {
            return
        }
        do {
            try credentials.wipe()
            notice = "The server unpaired this iPhone. Pair it again from the start."
        } catch {
            notice = "The server unpaired this iPhone, but its pairing could not be deleted here. Try unpairing again."
            return
        }
        generation += 1
        state = .enterServer
    }
}
