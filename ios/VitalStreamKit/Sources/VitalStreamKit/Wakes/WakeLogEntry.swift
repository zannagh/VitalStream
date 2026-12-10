import Foundation

/// One background wake: when, what woke the app, how many wakes it took in, and how it ended.
public struct WakeLogEntry: Codable, Equatable, Sendable, Identifiable {
    public let id: UUID
    public let date: Date
    public let trigger: WakeTrigger
    /// Wakes that arrived while this one waited or ran and were answered by it, this one included.
    public internal(set) var wakes: Int
    /// Nil while it runs, and for good when iOS ended the app before it was done.
    public internal(set) var outcome: WakeOutcome?

    init(id: UUID = UUID(), date: Date, trigger: WakeTrigger) {
        self.id = id
        self.date = date
        self.trigger = trigger
        wakes = 1
        outcome = nil
    }
}
