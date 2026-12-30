import Foundation

/// A recovery that was set aside on this iPhone, for the start page and the settings.
public struct SetAsideRecovery: Equatable, Identifiable, Sendable {
    public let id: UUID
    /// The server, the account and the time; all nil when the file cannot be opened now. It is listed all the same.
    public let server: ServerAddress?
    public let accountId: UUID?
    public let setAsideAt: Date?

    init(id: UUID, _ copy: ParkedRecovery?) {
        self.id = id
        let record = try? copy?.record()
        server = record?.server
        accountId = copy?.accountId
        setAsideAt = copy.map { Date(timeIntervalSince1970: Double($0.parkedAtMs) / 1000) }
    }
}
