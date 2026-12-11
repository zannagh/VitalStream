import Foundation

/// The demo's synthetic content, for App Review and screenshots. Everything here is made up and fixed in code: there
/// is no server, no HealthKit and no network behind it, and it never reads what a real pairing stored.
public enum DemoData {
    public struct Reading: Identifiable, Equatable, Sendable {
        public var id: String { name }
        public let name: String
        public let hoursAgo: Int
    }

    public struct Upload: Identifiable, Equatable, Sendable {
        public var id: String { name }
        public let name: String
        public let records: Int
        public let minutesAgo: Int
    }

    public static let server = "demo.vitalstream.invalid"
    /// The server's name on the demo's screens: there is none.
    public static let serverName = "demo (no server)"

    /// Shaped like a recovery kit, recovers nothing.
    public static let recoveryCode = "DEMO-0000-0000-0000-0000-0000"
    public static let identityWords = ["demo", "only", "sample", "words", "not", "a", "real", "key"]

    /// Recent uploads, relative to now.
    public static let uploads = [
        Upload(name: "Steps", records: 48, minutesAgo: 12),
        Upload(name: "Heart rate", records: 131, minutesAgo: 12),
        Upload(name: "Active energy", records: 64, minutesAgo: 47),
        Upload(name: "Sleep", records: 3, minutesAgo: 9 * 60),
    ]

    /// Time of last data per type, relative to now, spread over all three freshness states.
    public static let readings = [
        Reading(name: "Steps", hoursAgo: 2),
        Reading(name: "Heart rate", hoursAgo: 5),
        Reading(name: "Sleep", hoursAgo: 80),
        Reading(name: "Weight", hoursAgo: 24 * 19),
    ]

    /// The wake log: how each wake ended, newest first.
    static func wakes(now: Date) -> [WakeLogEntry] {
        [
            wake(.observer, minutesAgo: 12, wakes: 3, .uploaded(179), now: now),
            wake(.refresh, minutesAgo: 47, wakes: 1, .uploaded(64), now: now),
            wake(.unlock, minutesAgo: 3 * 60, wakes: 1, .uploaded(0), now: now),
            wake(.observer, minutesAgo: 9 * 60, wakes: 2, .locked, now: now),
            wake(.processing, minutesAgo: 20 * 60, wakes: 1, .uploaded(412), now: now),
        ]
    }

    /// The diagnostics rows: samples in Health and uploaded, all caught up.
    static func types(now: Date) -> [TypeDiagnostics] {
        [
            row("HKQuantityTypeIdentifierStepCount", inHealth: 18_402, uploaded: 48, now: now),
            row("HKQuantityTypeIdentifierHeartRate", inHealth: 96_310, uploaded: 131, now: now),
            row("HKQuantityTypeIdentifierRestingHeartRate", inHealth: 365, uploaded: 1, now: now),
            row("HKQuantityTypeIdentifierActiveEnergyBurned", inHealth: 41_877, uploaded: 64, now: now),
            row("HKCategoryTypeIdentifierSleepAnalysis", inHealth: 2_190, uploaded: 3, now: now),
            row("HKQuantityTypeIdentifierBodyMass", inHealth: 52, uploaded: 0, now: now),
        ]
    }

    private static func wake(
        _ trigger: WakeTrigger, minutesAgo: Int, wakes: Int, _ outcome: WakeOutcome, now: Date
    ) -> WakeLogEntry {
        var entry = WakeLogEntry(date: now.addingTimeInterval(-Double(minutesAgo) * 60), trigger: trigger)
        entry.wakes = wakes
        entry.outcome = outcome
        return entry
    }

    private static func row(_ type: String, inHealth: Int, uploaded: Int, now: Date) -> TypeDiagnostics {
        TypeDiagnostics(
            type: type, group: VS1TypeGroups.group(of: type), request: .asked, healthCount: inHealth,
            range: now.addingTimeInterval(-365 * 86_400)...now.addingTimeInterval(-12 * 60), acknowledged: uploaded,
            anchor: .caughtUp)
    }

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
