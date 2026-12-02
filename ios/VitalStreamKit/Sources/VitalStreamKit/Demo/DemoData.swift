import Foundation

/// The demo's synthetic content, for App Review and screenshots. Everything here is made up and fixed in code: there
/// is no server, no HealthKit and no network behind it, and it never reads what a real pairing stored.
public enum DemoData {
    public struct Reading: Identifiable, Equatable, Sendable {
        public var id: String { name }
        public let name: String
        public let hoursAgo: Int
    }

    public struct Group: Identifiable, Equatable, Sendable {
        public var id: String { name }
        public let name: String
        public let types: Int
    }

    public static let server = "demo.vitalstream.invalid"

    /// Time of last data per type, relative to now, spread over all three freshness states.
    public static let readings = [
        Reading(name: "Steps", hoursAgo: 2),
        Reading(name: "Heart rate", hoursAgo: 5),
        Reading(name: "Sleep", hoursAgo: 80),
        Reading(name: "Weight", hoursAgo: 24 * 19),
    ]

    public static let groups = [
        Group(name: "activity", types: 12),
        Group(name: "body", types: 9),
        Group(name: "heart", types: 6),
        Group(name: "sleep", types: 3),
    ]

    public static func notices(now: Date = Date()) -> [NoticeItem] {
        [
            NoticeItem(
                id: UUID(uuidString: "00000000-0000-4000-8000-0000000000d1")!, kind: "DeviceEnrolled",
                device: .init(model: "Demo iPhone", enrolledAt: now.addingTimeInterval(-86_400)),
                createdAt: now.addingTimeInterval(-86_400)),
            NoticeItem(
                id: UUID(uuidString: "00000000-0000-4000-8000-0000000000d2")!, kind: "GroupRotated", group: "heart",
                createdAt: now.addingTimeInterval(-3 * 86_400)),
            NoticeItem(
                id: UUID(uuidString: "00000000-0000-4000-8000-0000000000d3")!, kind: "CredentialCreated",
                credential: .init(id: UUID(uuidString: "00000000-0000-4000-8000-0000000000c1")!, name: "Demo dashboard"),
                createdAt: now.addingTimeInterval(-6 * 86_400), read: true),
        ]
    }
}

/// The demo's notices: a fixed list, no request is made.
public struct DemoNoticeSource: NoticeSource {
    public init() {}

    public func feed() async throws -> NoticeFeed {
        NoticeFeed(notices: DemoData.notices())
    }

    /// Nothing is pending in the demo.
    public func cancel(_ pending: PendingRequest) async throws {}
}
