import Foundation
import Observation

/// The in-app notices: the list, how many were not seen yet, and cancelling a pending reset or deletion.
@MainActor
@Observable
public final class NoticeCenter {
    public private(set) var feed: NoticeFeed?
    /// The last refresh failed. The list shown, if any, is the old one.
    public private(set) var failed = false
    public private(set) var cancelFailed = false
    public private(set) var isLoading = false
    private var seen: Set<String>

    @ObservationIgnored private let source: any NoticeSource
    @ObservationIgnored private let log: SeenNotices
    /// Grows at every `reset`; an answer that was asked for before it is dropped.
    @ObservationIgnored private var generation = 0
    /// Grows with every load; only the newest load's answer is kept.
    @ObservationIgnored private var loads = 0
    @ObservationIgnored private let onUnpaired: @MainActor () -> Void

    /// `onUnpaired` runs when the server answers a cancel with "I do not know this phone".
    public init(source: any NoticeSource, log: SeenNotices, onUnpaired: @escaping @MainActor () -> Void = {}) {
        self.onUnpaired = onUnpaired
        self.source = source
        self.log = log
        seen = log.ids
    }

    /// Notices neither read on the server's page nor shown here already.
    public var unreadCount: Int {
        feed?.notices.filter { isUnread($0) }.count ?? 0
    }

    public func isUnread(_ notice: NoticeItem) -> Bool {
        (!notice.read || NoticeText.security.contains(notice.kind)) && !seen.contains(notice.id.uuidString)
    }

    public func load() async {
        guard !isLoading else {
            return
        }
        await refresh()
    }

    private func refresh() async {
        isLoading = true
        let started = generation
        loads += 1
        let mine = loads
        defer {
            if mine == loads && started == generation {
                isLoading = false
            }
        }
        do {
            let fresh = try await source.feed()
            guard mine == loads, started == generation else {
                return
            }
            feed = fresh
            failed = false
        } catch {
            if mine == loads && started == generation {
                failed = true
            }
        }
    }

    /// Cancels a pending reset or deletion, then reads the feed again. A server that no longer knows this phone
    /// (held back, then unpaired there) ends the pairing here.
    public func cancel(_ pending: PendingRequest) async {
        cancelFailed = false
        let started = generation
        do {
            try await source.cancel(pending)
        } catch DeviceSessionError.unpaired, DeviceSessionError.notPaired, APIError.unauthorized {
            if started == generation {
                reset()
                onUnpaired()
            }
            return
        } catch {
            if started == generation {
                cancelFailed = true
            }
            return
        }
        guard started == generation else {
            return
        }
        await refresh()
    }

    /// Called when the list is closed: what it showed counts as seen from now on.
    public func markShownAsSeen() {
        log.insert(feed?.notices.map(\.id) ?? [])
        seen = log.ids
    }

    /// Unpairing: nothing of the old pairing stays, and an answer still on its way is dropped.
    public func reset() {
        generation += 1
        feed = nil
        failed = false
        cancelFailed = false
        isLoading = false
        seen = log.ids
    }
}
