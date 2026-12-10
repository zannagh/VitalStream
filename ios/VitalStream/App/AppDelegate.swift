import UIKit

/// Registers the HealthKit observers and background task handlers at launch. The system relaunches the app for them in
/// the background, often with no window and no scene, so this is the one place that always runs.
final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(
        _ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil
    ) -> Bool {
        AppServices.shared.launch()
        return true
    }
}
