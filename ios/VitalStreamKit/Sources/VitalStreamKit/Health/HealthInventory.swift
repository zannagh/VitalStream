import Foundation

/// What the health store holds, for the diagnostics screen. Read on the phone only; nothing of it is uploaded.
public protocol HealthInventory: Sendable {
    func requestStatus(of type: String) async -> HealthRequestStatus
    /// The start of the oldest and of the newest sample, or nil when there is none (or reading is not allowed).
    func dateRange(of type: String) async throws -> ClosedRange<Date>?
    /// How many samples the store holds; reads them all in pages, so it takes a while for large types. `soFar` gets the
    /// number after each page.
    func count(of type: String, soFar: @escaping @Sendable (Int) -> Void) async throws -> Int
}
