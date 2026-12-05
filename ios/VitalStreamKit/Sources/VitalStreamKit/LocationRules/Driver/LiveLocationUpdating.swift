import Foundation

/// Live location updates with a background activity session (`CLLocationUpdate.liveUpdates` in the app). Fixes and
/// stationary reports go back to `LocationRulesDriver`.
@MainActor
public protocol LiveLocationUpdating: AnyObject {
    func start(accuracy: TrackingAccuracy)
    /// Stops the updates and ends the background session.
    func stop()
}
