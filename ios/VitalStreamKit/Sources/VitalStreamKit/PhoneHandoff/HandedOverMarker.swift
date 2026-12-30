/// What this phone notes when it hands its key over to a new phone (`PhoneKeyRetirement`).
struct HandedOverMarker: Codable, Equatable {
    /// The key epoch that was handed over. Keys of a later one came to this phone afterwards and are never deleted for it.
    let keyEpoch: Int64
    /// The server said this phone is unpaired: the keys are to be deleted, and until all are the next launch goes on.
    var isDue = false
}
