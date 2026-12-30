import Foundation

/// What a recovery device remembers of its server across launches: when it last answered, and whether it refused this
/// iPhone's credential (401), after which only a tap asks again; and whether it took a sent change of keys. For one device at
/// a time; no secret.
@MainActor
public final class RecoveryMemory {
    private static let deviceKey = "recovery.device"
    private static let answerKey = "recovery.lastAnswer"
    private static let refusedKey = "recovery.refused"
    private static let acceptedKey = "recovery.acceptedDevice"

    private let defaults: UserDefaults

    public init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
    }

    func lastAnswer(_ device: UUID) -> Date? {
        isFor(device) ? defaults.object(forKey: Self.answerKey) as? Date : nil
    }

    func isRefused(_ device: UUID) -> Bool {
        isFor(device) && defaults.bool(forKey: Self.refusedKey)
    }

    func answered(_ device: UUID, at date: Date, refused: Bool) {
        defaults.set(device.uuidString, forKey: Self.deviceKey)
        defaults.set(date, forKey: Self.answerKey)
        defaults.set(refused, forKey: Self.refusedKey)
    }

    /// Whether the server clearly answered that it took the change this device sent last. False also when the app was closed
    /// before the answer came.
    func isAccepted(_ device: UUID) -> Bool {
        defaults.string(forKey: Self.acceptedKey) == device.uuidString
    }

    func setAccepted(_ device: UUID?) {
        defaults.set(device?.uuidString, forKey: Self.acceptedKey)
    }

    private func isFor(_ device: UUID) -> Bool {
        defaults.string(forKey: Self.deviceKey) == device.uuidString
    }
}
