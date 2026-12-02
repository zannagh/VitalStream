import Foundation
import Observation

/// The in-app notices: the list, and how many were not seen yet. Read only.
@MainActor
@Observable
public final class NoticeCenter {
    public private(set) var feed: NoticeFeed?
    public private(set) var failed = false
    public private(set) var isLoading = false
    private var seen: Set<String>

    @ObservationIgnored private let source: any NoticeSource
    @ObservationIgnored private let log: SeenNotices

    public init(source: any NoticeSource, log: SeenNotices) {
        self.source = source
        self.log = log
        seen = log.ids
    }

    /// Notices neither read on the server's page nor shown here already.
    public var unreadCount: Int {
        feed?.notices.filter { isUnread($0) }.count ?? 0
    }

    public func isUnread(_ notice: NoticeItem) -> Bool {
        !notice.read && !seen.contains(notice.id.uuidString)
    }

    public func load() async {
        guard !isLoading else {
            return
        }
        isLoading = true
        defer {
            isLoading = false
        }
        do {
            feed = try await source.feed()
            failed = false
        } catch {
            failed = true
        }
    }

    /// Called when the list is closed: what it showed counts as seen from now on.
    public func markShownAsSeen() {
        log.insert(feed?.notices.map(\.id) ?? [])
        seen = log.ids
    }
}
