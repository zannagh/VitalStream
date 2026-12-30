/// What this phone notes when it hands its key over to a new phone (`PhoneKeyRetirement`).
struct HandedOverMarker: Codable, Equatable {
    /// The key epoch that was handed over. Keys of a later one came to this phone afterwards and are never deleted for it.
    let keyEpoch: Int64
}
