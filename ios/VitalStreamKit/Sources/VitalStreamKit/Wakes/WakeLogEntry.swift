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
    /// True when the wake found the iPhone locked and waited until it was unlocked; nil otherwise, and in older entries.
    public internal(set) var afterUnlock: Bool?

    init(id: UUID = UUID(), date: Date, trigger: WakeTrigger) {
        self.id = id
        self.date = date
        self.trigger = trigger
        wakes = 1
        outcome = nil
    }

    /// What woke the app, with the wakes it answered: "Health updates ×196" counts wakes, not uploads.
    public var title: String {
        guard wakes > 1 else {
            return trigger.label
        }
        return trigger == .observer ? "Health updates ×\(wakes)" : "\(trigger.label), \(wakes) wakes"
    }

    /// How it ended, and whether that was after waiting for the unlock.
    public var status: String {
        guard let outcome else {
            return "Not finished"
        }
        return afterUnlock == true ? "\(outcome.text) after unlock" : outcome.text
    }
}
