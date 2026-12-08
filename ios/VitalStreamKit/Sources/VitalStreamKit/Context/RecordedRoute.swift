import Foundation

/// A route whose points went into the log, and how many, so its deletion reaches each of them.
struct RecordedRoute: Codable, Equatable, Sendable {
    let route: UUID
    let points: Int
}
