import Foundation

/// What the health store holds, for the diagnostics screen. Read on the phone only; nothing of it is uploaded.
public protocol HealthInventory: Sendable {
    func requestStatus(of type: String) async -> HealthRequestStatus
    /// The start of the oldest and of the newest sample, or nil when there is none (or reading is not allowed).
    func dateRange(of type: String) async throws -> ClosedRange<Date>?
    /// How many samples the store holds; reads them all in pages, so it takes a while for large types.
    func count(of type: String) async throws -> Int
    /// Asks for read access, for types the sync does not read, so they can be checked for data.
    func requestReadAccess(to types: [String]) async throws
}
