/// What a finished sync did.
public struct SyncReport: Equatable, Sendable {
    public internal(set) var uploaded = 0
    public internal(set) var deleted = 0

    public init(uploaded: Int = 0, deleted: Int = 0) {
        self.uploaded = uploaded
        self.deleted = deleted
    }
}
