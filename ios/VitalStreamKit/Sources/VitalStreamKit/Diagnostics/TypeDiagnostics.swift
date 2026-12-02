import Foundation

/// One row of the diagnostics screen: what Health holds of a type and how far the sync got. On the phone only.
public struct TypeDiagnostics: Identifiable, Equatable, Sendable {
    public var id: String { type }
    public let type: String
    /// The VS1 key group; nil when the map does not list the type.
    public let group: String?
    public var request: HealthRequestStatus = .unknown
    /// Samples in Health, once counted; while `isCounting` or with a `countError`, as many as were seen.
    public var healthCount: Int?
    public var isCounting = false
    /// Why counting ended early.
    public var countError: String?
    /// Start of the oldest and newest sample in Health.
    public var range: ClosedRange<Date>?
    /// Samples the server acknowledged since the app started.
    public var acknowledged: Int
    public var anchor: AnchorProgress
    public var lastError: String?

    /// The row of `type` from what the sync saved and what it saw since the app started.
    public static func make(type: String, state: SyncState?, progress: TypeProgress?) -> TypeDiagnostics {
        TypeDiagnostics(
            type: type, group: VS1TypeGroups.group(of: type), acknowledged: progress?.acknowledged ?? 0,
            anchor: anchor(of: type, state: state, progress: progress), lastError: progress?.lastError)
    }

    private static func anchor(of type: String, state: SyncState?, progress: TypeProgress?) -> AnchorProgress {
        let hasAnchor = state.map { $0.recentAnchors[type] != nil || $0.historyAnchors[type] != nil } ?? false
        if let progress, progress.isCaughtUp {
            return .caughtUp
        }
        if !hasAnchor {
            return .none
        }
        return progress == nil ? .saved : .partial
    }
}
