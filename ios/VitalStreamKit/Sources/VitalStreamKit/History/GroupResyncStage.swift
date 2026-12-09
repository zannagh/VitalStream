import Foundation

/// Where one group's history re-sync stands, for the phone's progress view (S4). `read` counts records Health gave from
/// other sources; `resealed` of `baseline` are those the server held from before the move and sealed again.
public enum GroupResyncStage: Equatable, Sendable {
    /// Still reading its history under this key epoch.
    case reading(read: Int, resealed: Int, baseline: Int)
    /// Read to its end, but these types have series to read again.
    case waiting(types: [String], resealed: Int, baseline: Int)
    /// Read in full under this key epoch.
    case readInFull(read: Int, resealed: Int, baseline: Int)
}

extension HistoryResyncProgress {
    /// The groups of this re-sync, by name, with their stage.
    public var stages: [(group: String, stage: GroupResyncStage)] {
        groups.keys.sorted().map { ($0, stage(of: $0)) }
    }

    /// The stage of `group`; `.reading` from nothing for a group this re-sync does not know.
    public func stage(of group: String) -> GroupResyncStage {
        guard let resync = groups[group] else {
            return .reading(read: 0, resealed: 0, baseline: 0)
        }
        let read = resync.read.values.reduce(0, +)
        guard resync.historyRead else {
            return .reading(read: read, resealed: resync.resealed, baseline: resync.baseline)
        }
        if let deferred = deferredTypes[group], !deferred.isEmpty {
            return .waiting(types: deferred.sorted(), resealed: resync.resealed, baseline: resync.baseline)
        }
        return .readInFull(read: read, resealed: resync.resealed, baseline: resync.baseline)
    }
}
