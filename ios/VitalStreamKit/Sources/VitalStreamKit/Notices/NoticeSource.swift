import Foundation

/// Where notices come from: the server, or the demo's fixed list.
public protocol NoticeSource: Sendable {
    func feed() async throws -> NoticeFeed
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
}
