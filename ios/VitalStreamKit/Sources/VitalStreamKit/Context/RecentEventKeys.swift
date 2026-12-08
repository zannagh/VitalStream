import Foundation

/// The events recorded last, by what they say, so one iOS hands over again is not recorded twice. iOS may give the same
/// fix or visit again: when monitoring starts in a new process, when the app relaunches for an event, or with a Wi-Fi
/// fix the significant-change monitor reports as well. Two events are the same when their type, exact time and place
/// (or device event) are; the source is left out, so a Wi-Fi fix reported again as a move stays the Wi-Fi fix. Kept
/// with the log, so a repeat after the first was sent and dropped is caught too.
struct RecentEventKeys: Codable, Equatable {
    /// How many keys are kept: far more than iOS repeats, far fewer than a day of track points.
    static let keep = 128

    private(set) var keys: [String] = []

    /// False when an event like this one was recorded lately; otherwise it is noted.
    mutating func admit(_ event: ContextEvent) -> Bool {
        guard let key = Self.key(of: event) else {
            return true
        }
        guard !keys.contains(key) else {
            return false
        }
        keys.append(key)
        if keys.count > Self.keep {
            keys.removeFirst(keys.count - Self.keep)
        }
        return true
    }

    /// Nil for a deletion and a track point: iOS never repeats those, and track points come many a minute, so they
    /// would push out the keys of the events it does repeat.
    static func key(of event: ContextEvent) -> String? {
        guard event.deletes == nil, event.type != ContextEvent.trackType else {
            return nil
        }
        let millis = Int64((event.time.timeIntervalSince1970 * 1000).rounded())
        if let location = event.location {
            return "\(event.type)|\(millis)|\(location.latitude)|\(location.longitude)"
        }
        return "\(event.type)|\(millis)|\(event.device?.event.rawValue ?? "")"
    }
}
