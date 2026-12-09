import Foundation

/// What the sync remembers between runs. Nothing in it is a credential and it never leaves the phone: anchors, the
/// salt of the source ids, the start of the recent window, when a sync last completed and until when the server asked
/// it to pause. It belongs to one pairing and goes when that is wiped.
public struct SyncState: Equatable, Sendable, Codable {
    /// Anchors of an older scan are dropped once and everything is read again. Scan 2 recovers phones whose anchors
    /// version 1 lost (it deleted the state when the Keychain could not be read for a moment) or saved while a read
    /// permission was still missing; the server refuses the samples it already holds, which costs no upload budget.
    public static let currentScan = 2
    /// How far back the recent window reaches when a scan starts.
    public static let recentWindow: TimeInterval = 14 * 24 * 3600

    public let deviceId: UUID
    public let sourceSalt: Data
    public var lastCompleted: Date?
    public var scan: Int
    /// Samples starting from here are read first (`recentAnchors`), older ones after (`historyAnchors`).
    public var windowStart: Date
    public var recentAnchors: [String: Data]
    public var historyAnchors: [String: Data]
    /// No upload before this time: the server refused one with a long `Retry-After` (429) or said storage is full (413).
    public var pausedUntil: Date?
    /// The group the next round starts with, so a run cut short (a background task running out of time) does not hand
    /// the first groups their turn again while the later ones wait.
    public var nextGroup: String?
    /// A re-scan's history is still being read; it waits for an inexpensive network or charging.
    public var rescanPending: Bool
    /// The types this app could sync at the last run (it knows them and holds the group's key), or nil before any run
    /// that noted them. Only names of types the app knows, not what a person has.
    public var knownTypes: [String]?
    /// Types that appeared after the first run (a newer app, a group key that arrived). Their recent window is read at
    /// once; their history waits for an inexpensive network or charging, as a re-scan's does, until it has been read.
    public var newTypes: [String]
    /// Series Health has not yet given whole, each read again later (see `DeferredSeries`). Local only.
    public var deferredSeries: [DeferredSeries]
    /// The server refused context data (the owner has it off on the web); none is sent before this time. Local only.
    public var contextPausedUntil: Date?

    /// Per group, the first UTC day (its start in microseconds) whose hourly summary is not yet written. Local only.
    public var summaryNext: [String: Int64]
    /// The server refused a summary batch; none is written before this time, so a refusal is not repeated each sync.
    public var summariesPausedUntil: Date?
    /// Under phone keys: the key epoch whose history re-sync this state started (docs/phone-keys.md, S3). Local only.
    public var historyResyncEpoch: Int64?
    /// Per group, its part of that re-sync. Local only.
    public var resync: [String: GroupResync] = [:]

    /// How long summaries wait after the server refused a batch of them.
    public static let summaryPause: TimeInterval = 7 * 24 * 3600

    /// How long context data waits after the server refused it.
    public static let contextPause: TimeInterval = 6 * 3600

    public init(deviceId: UUID, now: Date) {
        self.deviceId = deviceId
        var generator = SystemRandomNumberGenerator()
        sourceSalt = Data((0..<32).map { _ in UInt8.random(in: .min ... .max, using: &generator) })
        scan = Self.currentScan
        windowStart = now.addingTimeInterval(-Self.recentWindow)
        recentAnchors = [:]
        historyAnchors = [:]
        rescanPending = false
        newTypes = []
        deferredSeries = []
        summaryNext = [:]
    }

    /// A state written before scans were counted is scan 1; its `anchors` are not read.
    public init(from decoder: any Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        deviceId = try container.decode(UUID.self, forKey: .deviceId)
        sourceSalt = try container.decode(Data.self, forKey: .sourceSalt)
        lastCompleted = try container.decodeIfPresent(Date.self, forKey: .lastCompleted)
        scan = try container.decodeIfPresent(Int.self, forKey: .scan) ?? 1
        windowStart = try container.decodeIfPresent(Date.self, forKey: .windowStart) ?? .distantPast
        recentAnchors = try container.decodeIfPresent([String: Data].self, forKey: .recentAnchors) ?? [:]
        historyAnchors = try container.decodeIfPresent([String: Data].self, forKey: .historyAnchors) ?? [:]
        pausedUntil = try container.decodeIfPresent(Date.self, forKey: .pausedUntil)
        nextGroup = try container.decodeIfPresent(String.self, forKey: .nextGroup)
        rescanPending = try container.decodeIfPresent(Bool.self, forKey: .rescanPending) ?? false
        knownTypes = try container.decodeIfPresent([String].self, forKey: .knownTypes)
        newTypes = try container.decodeIfPresent([String].self, forKey: .newTypes) ?? []
        deferredSeries = try container.decodeIfPresent([DeferredSeries].self, forKey: .deferredSeries) ?? []
        contextPausedUntil = try container.decodeIfPresent(Date.self, forKey: .contextPausedUntil)
        summaryNext = try container.decodeIfPresent([String: Int64].self, forKey: .summaryNext) ?? [:]
        summariesPausedUntil = try container.decodeIfPresent(Date.self, forKey: .summariesPausedUntil)
        historyResyncEpoch = try container.decodeIfPresent(Int64.self, forKey: .historyResyncEpoch)
        resync = try container.decodeIfPresent([String: GroupResync].self, forKey: .resync) ?? [:]
    }

    /// Whether the anchors belong to an older scan and everything has to be read again.
    public var needsRescan: Bool {
        scan < Self.currentScan
    }

    /// Drops every anchor and starts reading again, recent window first. The salt stays, so source ids do not change.
    public mutating func startScan(now: Date) {
        scan = Self.currentScan
        windowStart = now.addingTimeInterval(-Self.recentWindow)
        recentAnchors = [:]
        historyAnchors = [:]
        lastCompleted = nil
        nextGroup = nil
        rescanPending = true
    }

    /// Under phone keys, once per key epoch: reads everything again, so the whole history goes up under that epoch's keys
    /// and the server seals its older rows again in place. `baseline` is what the server held under older epochs per group
    /// just before.
    public mutating func startHistoryResync(keyEpoch: Int64, now: Date, baseline: [String: Int]) {
        guard historyResyncEpoch != keyEpoch else {
            return
        }
        startScan(now: now)
        historyResyncEpoch = keyEpoch
        resync = baseline.mapValues { GroupResync(baseline: $0) }
    }

    /// The types of `group` with series still to be read again: until they are, its history is not complete.
    public func deferredTypes(of group: String) -> Set<String> {
        Set(deferredSeries.map(\.type).filter { VS1TypeGroups.group(of: $0) == group })
    }

    /// Notes the types that can be synced now. Those not known at the last run are new. A state that never noted any
    /// (from an app before this one) has nothing to compare with: if it has synced before, every type whose history has
    /// no anchor yet is new. A first sync has synced nothing, so nothing is new.
    public mutating func noteTypes(_ current: [String]) {
        if let known = knownTypes {
            let added = current.filter { !known.contains($0) && !newTypes.contains($0) }
            newTypes = (newTypes + added).sorted()
        } else if lastCompleted != nil || !historyAnchors.isEmpty || !recentAnchors.isEmpty {
            newTypes = current.filter { historyAnchors[$0] == nil }.sorted()
        }
        knownTypes = current.sorted()
    }

    /// Notes series left out of a page, to be read again later.
    public mutating func deferSeries(_ series: [UUID], of type: String, now: Date) {
        for uuid in series where !deferredSeries.contains(where: { $0.uuid == uuid }) {
            deferredSeries.append(DeferredSeries(type: type, uuid: uuid, failures: 0, retryAt: now.addingTimeInterval(DeferredSeries.backoff(after: 0))))
        }
    }

    /// The type's history has been read to its end.
    public mutating func historyRead(of type: String) {
        newTypes.removeAll { $0 == type }
    }

    public func window(recent: Bool) -> SampleWindow {
        recent ? .startingFrom(windowStart) : .startingBefore(windowStart)
    }

    public func anchor(of type: String, recent: Bool) -> Data? {
        recent ? recentAnchors[type] : historyAnchors[type]
    }

    public mutating func setAnchor(_ anchor: Data?, of type: String, recent: Bool) {
        guard let anchor else {
            return
        }
        if recent {
            recentAnchors[type] = anchor
        } else {
            historyAnchors[type] = anchor
        }
    }

    private enum CodingKeys: String, CodingKey {
        case deviceId, sourceSalt, lastCompleted, scan, windowStart, recentAnchors, historyAnchors, pausedUntil, nextGroup
        case rescanPending, knownTypes, newTypes, deferredSeries, contextPausedUntil, summaryNext
        case summariesPausedUntil, historyResyncEpoch, resync
    }
}
