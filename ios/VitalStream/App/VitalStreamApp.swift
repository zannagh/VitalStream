import SwiftUI
import VitalStreamKit

@main
struct VitalStreamApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var delegate

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(AppServices.shared.pairing)
        }
    }
}
