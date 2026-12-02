import UserNotifications
import VitalStreamKit

/// A local notification that a write waits for confirmation. It never says what the value is: a notification shows on
/// the lock screen. Provisional authorization delivers it quietly and shows no permission prompt.
struct SystemWriteNotifier: WriteNotifying {
    func writesWaiting(count: Int) async {
        let center = UNUserNotificationCenter.current()
        guard (try? await center.requestAuthorization(options: [.alert, .provisional])) == true else {
            return
        }
        let content = UNMutableNotificationContent()
        content.title = "VitalStream"
        content.body = count == 1
            ? "An app asks to write to Apple Health. Open VitalStream to confirm or decline."
            : "\(count) apps ask to write to Apple Health. Open VitalStream to confirm or decline."
        try? await center.add(UNNotificationRequest(identifier: "writes-waiting", content: content, trigger: nil))
    }
}
