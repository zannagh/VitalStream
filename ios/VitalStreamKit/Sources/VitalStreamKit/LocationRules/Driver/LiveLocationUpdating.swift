import Foundation

/// Live location updates with a background activity session (`CLLocationUpdate.liveUpdates` in the app). Fixes and
/// stationary reports go back to `LocationRulesDriver`.
@MainActor
public protocol LiveLocationUpdating: AnyObject {
    /// False when iOS refused them (in the background without Always authorization or the background mode).
    func start(accuracy: TrackingAccuracy) -> Bool
    /// Stops the updates and ends the background session.
    func stop()
}
