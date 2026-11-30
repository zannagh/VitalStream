import UIKit

/// HealthKit and the system's task scheduler relaunch the app in the background, often without any window, so the
/// observers and task handlers are registered here at launch.
final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(
        _ application: UIApplication,
        didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil
    ) -> Bool {
        AppServices.shared.launch()
        return true
    }
}
