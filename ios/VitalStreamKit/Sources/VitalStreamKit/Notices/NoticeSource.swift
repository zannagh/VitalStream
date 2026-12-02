import Foundation

/// Where notices come from: the server, or the demo's fixed list.
public protocol NoticeSource: Sendable {
    func feed() async throws -> NoticeFeed
    /// Cancels the pending reset or deletion. The server only knows these two; requesting a deletion is web-only.
    func cancel(_ pending: PendingRequest) async throws
}

/// What a device may cancel from the app.
public enum PendingRequest: Sendable, Equatable {
    case reset
    case deletion

    var path: String {
        switch self {
        case .reset: "sync/v1/reset"
        case .deletion: "sync/v1/deletion"
        }
    }
}

/// `GET /sync/v1/notices` with the device credential. Read only: a device cannot mark a notice read.
public struct NoticeClient: NoticeSource {
    private let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    public func feed() async throws -> NoticeFeed {
        try NoticeFeed.decode(await device.send("sync/v1/notices", method: "GET", body: nil))
    }

    /// `DELETE /sync/v1/reset` or `/deletion`. A 404 means nothing was pending any more, which is what was wanted.
    public func cancel(_ pending: PendingRequest) async throws {
        do {
            _ = try await device.send(pending.path, method: "DELETE", body: nil)
        } catch APIError.status(404) {
            return
        }
    }
}
