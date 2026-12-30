/// Passes the server's "unpaired" from the device session on to the pairing store that made it.
@MainActor
final class UnpairedListener {
    weak var store: PairingStore?

    nonisolated init() {}

    func unpaired(_ record: PairingRecord) {
        store?.serverSignedOut(record)
    }
}
