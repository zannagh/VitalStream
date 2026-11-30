import SwiftUI
import VitalStreamKit

@main
struct VitalStreamApp: App {
    @State private var pairing = PairingStore.system()

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(pairing)
        }
    }
}
