import Foundation
import VitalStreamKit

/// What the owner is shown about an item, in words.
struct WriteDescription {
    let write: VerifiedWrite

    var typeName: String {
        var name = write.type
        for prefix in ["HKQuantityTypeIdentifier", "HKCategoryTypeIdentifier"] where name.hasPrefix(prefix) {
            name.removeFirst(prefix.count)
        }
        return name.reduce(into: "") { text, character in
            if character.isUppercase, !text.isEmpty {
                text.append(" ")
            }
            text.append(character)
        }
    }

    var headline: String {
        switch write.action {
        case .create:
            "Write \(typeName)"
        case .delete:
            "Delete a \(typeName) entry"
        }
    }

    var valueText: String? {
        guard case .create(let value, let unit, _, _, let cycleStart) = write.action else {
            return nil
        }
        let number = value.formatted(.number.precision(.fractionLength(0...3)))
        return unit.map { "\(number) \($0)" } ?? "Value \(number)"
    }

    /// For menstrual flow: the owner confirms this too, it changes the cycles Health shows.
    var cycleText: String? {
        guard case .create(_, _, _, _, let cycleStart?) = write.action else {
            return nil
        }
        return cycleStart ? "Starts a new cycle" : "Does not start a cycle"
    }

    var timeText: String? {
        guard case .create(_, _, let start, let end, _) = write.action else {
            return nil
        }
        let style = Date.FormatStyle(date: .abbreviated, time: .shortened)
        return start == end ? start.formatted(style) : "\(start.formatted(style)) to \(end.formatted(style))"
    }

    var expiryText: String {
        Date(timeIntervalSince1970: Double(write.expiresAtMs) / 1000).formatted(.dateTime.day().month().hour().minute())
    }

    var tierText: String {
        write.tier == .restricted ? "Sensitive type: Face ID or your passcode confirms it." : "Standard type."
    }
}
