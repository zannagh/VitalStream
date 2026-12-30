import Foundation

/// A recovery that was set aside on this iPhone, for the start page and the settings.
public struct SetAsideRecovery: Equatable, Identifiable, Sendable {
    public let id: UUID
    /// The server, the account and the time; all nil when the file cannot be opened now. It is listed all the same.
    public let server: ServerAddress?
    public let accountId: UUID?
    public let setAsideAt: Date?
    /// Keys that made room for a continued recovery. The app cannot continue with them; they can only be deleted.
    public let isKeysOnly: Bool

    init(id: UUID, _ copy: ParkedRecovery?) {
        self.id = id
        let record = try? copy?.record()
        server = record?.server ?? copy?.server
        isKeysOnly = copy.map { $0.credentials == nil } ?? false
        accountId = copy?.accountId
        setAsideAt = copy.map { Date(timeIntervalSince1970: Double($0.parkedAtMs) / 1000) }
    }
}
