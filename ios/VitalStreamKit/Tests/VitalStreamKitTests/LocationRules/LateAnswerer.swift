import Foundation

/// Something that answers only when the test says so, and what the test sees of it.
@MainActor
final class LateAnswerer {
    weak var watched: LateAnswerer?
    var answer: (@Sendable () -> Void)?
}
