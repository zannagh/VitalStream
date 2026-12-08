import Foundation

/// A route whose points went into the log, and the indices of the fixes kept, so its deletion reaches each of them.
struct RecordedRoute: Codable, Equatable, Sendable {
    let route: UUID
    let indices: [Int]
}
