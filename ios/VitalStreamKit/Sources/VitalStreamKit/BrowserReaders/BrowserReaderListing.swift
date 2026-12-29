import Foundation

/// A browser reader as the server lists it for the phone (`GET /sync/v1/browser-grants`), and what the owner should do
/// about it on the re-approval list.
public struct BrowserReaderListing: Decodable, Equatable, Sendable, Identifiable {
    public let id: UUID
    public let groups: [String]
    public let createdAt: Date
    public let expiresAt: Date
    public let lastUsedAt: Date?
    public let stoppedAt: Date?

    public enum State: Equatable, Sendable {
        case reading
        /// Ends within a week: approve again from the list.
        case endingSoon
        case expired
        /// Stopped from the web: the server serves nothing for it, and the phone should sign its removal.
        case stoppedFromWeb
    }

    public func state(at now: Date) -> State {
        if stoppedAt != nil { return .stoppedFromWeb }
        if expiresAt <= now { return .expired }
        return expiresAt.timeIntervalSince(now) < 7 * 86_400 ? .endingSoon : .reading
    }
}

/// The phone's calls for browser readers. A server-key account gets 404, so `list()` answers nil and nothing is shown.
public struct BrowserReaderClient: Sendable {
    private let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    public func list() async throws -> [BrowserReaderListing]? {
        do {
            return try ServerJSON.decoder().decode([BrowserReaderListing].self, from: await device.send("sync/v1/browser-grants", method: "GET", body: nil))
        } catch APIError.status(404) {
            return nil
        }
    }

    /// The browser's request by the QR's id, as the server holds it; nil when the server knows none.
    public func request(_ id: UUID) async throws -> BrowserRequestView? {
        do {
            let path = "sync/v1/browser-grants/requests/\(id.uuidString.lowercased())"
            return try ServerJSON.decoder().decode(BrowserRequestView.self, from: await device.send(path, method: "GET", body: nil))
        } catch APIError.status(404) {
            return nil
        }
    }

    /// Sends the approval; the change 0 manifest that lists it must have been accepted first.
    public func send(_ approval: BrowserApproval) async throws {
        try await send(approval.uploadBody())
    }

    func send(_ body: Data, atItsTurn: @escaping @Sendable () async throws -> Void = {}) async throws {
        _ = try await device.sendReadingRefusal("sync/v1/browser-grants", method: "POST", body: body, atItsTurn: atItsTurn)
    }
}
