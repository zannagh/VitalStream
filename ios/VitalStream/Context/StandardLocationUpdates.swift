import CoreLocation
import Foundation
import VitalStreamKit

/// Location updates through a `CLLocationManager`, for a session that starts while the app is in the background: a
/// `CLBackgroundActivitySession` may not start there. Needs Always authorization and the `location` background mode;
/// without either nothing starts.
@MainActor
final class StandardLocationUpdates: NSObject, CLLocationManagerDelegate {
    var onFix: (@MainActor (LocationFix) -> Void)?
    private var manager: CLLocationManager?

    /// False when it cannot run here.
    func start(accuracy: TrackingAccuracy) -> Bool {
        stop()
        let manager = CLLocationManager()
        guard manager.authorizationStatus == .authorizedAlways, LocationRulesRunner.backgroundLocation else {
            return false
        }
        manager.delegate = self
        manager.desiredAccuracy = switch accuracy {
        case .tenMeters: kCLLocationAccuracyBest
        case .hundredMeters: kCLLocationAccuracyHundredMeters
        case .kilometer: kCLLocationAccuracyKilometer
        }
        manager.activityType = .fitness
        manager.pausesLocationUpdatesAutomatically = false
        manager.allowsBackgroundLocationUpdates = true
        manager.showsBackgroundLocationIndicator = true
        manager.startUpdatingLocation()
        self.manager = manager
        return true
    }

    func stop() {
        manager?.stopUpdatingLocation()
        manager?.allowsBackgroundLocationUpdates = false
        manager = nil
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let location = locations.last else {
            return
        }
        let fix = LocationFix(location)
        Task { @MainActor in self.onFix?(fix) }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: any Error) {}
}
