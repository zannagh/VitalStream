import CoreLocation
import Foundation
import UIKit
import VitalStreamKit

/// Live location updates for an activity session, with a `CLBackgroundActivitySession` so they go on in the background
/// (the blue indicator). Best accuracy uses the fitness configuration; the spacing between points is the driver's. A
/// session that starts while the app is in the background (a wake) uses `StandardLocationUpdates` instead, since the
/// background session may not start there.
@MainActor
final class ActivitySessionUpdates: LiveLocationUpdating {
    var onFix: (@MainActor (LocationFix) -> Void)?
    var onStationary: (@MainActor () -> Void)?
    private var updates: Task<Void, Never>?
    private var background: CLBackgroundActivitySession?
    private let fallback = StandardLocationUpdates()

    init() {
        fallback.onFix = { [weak self] fix in self?.onFix?(fix) }
    }

    func start(accuracy: TrackingAccuracy) -> Bool {
        stop()
        guard UIApplication.shared.applicationState != .background else {
            return fallback.start(accuracy: accuracy)
        }
        background = CLBackgroundActivitySession()
        let configuration: CLLocationUpdate.LiveConfiguration = accuracy == .tenMeters ? .fitness : .default
        updates = Task { [weak self] in
            do {
                for try await update in CLLocationUpdate.liveUpdates(configuration) {
                    if Self.isStationary(update) {
                        self?.onStationary?()
                    } else if let location = update.location {
                        self?.onFix?(LocationFix(location))
                    }
                }
            } catch {
                // Updates ended; the next decision starts them again.
            }
        }
        return true
    }

    // iOS 17 is left without it (its name there is deprecated): the no-motion and slow-speed stops cover it.
    private nonisolated static func isStationary(_ update: CLLocationUpdate) -> Bool {
        if #available(iOS 18, *) {
            return update.stationary
        }
        return false
    }

    func stop() {
        fallback.stop()
        updates?.cancel()
        updates = nil
        background?.invalidate()
        background = nil
    }
}

extension LocationFix {
    /// A fix as the engine takes it; a negative speed means iOS did not know it.
    init(_ location: CLLocation) {
        self.init(
            latitude: location.coordinate.latitude, longitude: location.coordinate.longitude,
            accuracy: location.horizontalAccuracy, speed: location.speed)
    }
}
