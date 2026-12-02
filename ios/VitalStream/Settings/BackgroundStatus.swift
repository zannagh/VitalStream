import BackgroundTasks
import SwiftUI

/// What iOS lets the app do in the background right now, and when the next run may start. iOS decides whether it does.
struct BackgroundStatus: Equatable {
    var refreshAllowed: Bool
    var lowPowerMode: Bool
    var nextRun: Date?

    @MainActor
    static func current() async -> BackgroundStatus {
        let pending = await BGTaskScheduler.shared.pendingTaskRequests()
        return BackgroundStatus(
            refreshAllowed: UIApplication.shared.backgroundRefreshStatus == .available,
            lowPowerMode: ProcessInfo.processInfo.isLowPowerModeEnabled,
            nextRun: pending.compactMap(\.earliestBeginDate).min())
    }
}

struct BackgroundSection: View {
    let status: BackgroundStatus?

    var body: some View {
        Section {
            if let status {
                row("Background App Refresh", status.refreshAllowed ? "On" : "Off")
                if status.lowPowerMode {
                    Label("Low Power Mode pauses background sync.", systemImage: "battery.25")
                }
                if let next = status.nextRun {
                    LabeledContent("Next run not before") {
                        Text(next, format: .dateTime.day().month().hour().minute())
                    }
                }
            } else {
                ProgressView().accessibilityLabel("Loading")
            }
        } header: {
            Label("Background sync", systemImage: "moon.zzz")
        } footer: {
            Text("iOS decides when background runs happen. Open VitalStream now and then to catch up.")
        }
    }

    private func row(_ title: LocalizedStringKey, _ value: LocalizedStringKey) -> some View {
        LabeledContent(title) { Text(value) }
    }
}
