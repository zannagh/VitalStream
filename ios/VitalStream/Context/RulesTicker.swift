import Foundation
import VitalStreamKit

/// Sends the driver's tick at the time it asks for, while the app runs. A suspended app gets its next look on a wake.
@MainActor
final class RulesTicker: LocationRulesTicking {
    var onTick: (@MainActor () async -> Void)?
    private var pending: Task<Void, Never>?

    func schedule(at date: Date?) {
        pending?.cancel()
        pending = nil
        guard let date else {
            return
        }
        pending = Task { [weak self] in
            try? await Task.sleep(for: .seconds(max(1, date.timeIntervalSinceNow)))
            guard !Task.isCancelled else {
                return
            }
            await self?.onTick?()
        }
    }
}
