import UserNotifications
import VitalStreamKit

/// Local notifications about the server's keys. Provisional authorization delivers them quietly and never shows a
/// permission prompt.
struct SystemSyncNotifier: SyncNotifying {
    func keysRotated() async {
        await post("keys-rotated", "Your server's keys were rotated, signed by your previous key. Sync continues.")
    }

    func syncStopped(_ explanation: String) async {
        await post("sync-stopped", explanation)
    }

    /// The same identifier replaces an earlier notification instead of piling up.
    private func post(_ identifier: String, _ text: String) async {
        let center = UNUserNotificationCenter.current()
        guard (try? await center.requestAuthorization(options: [.alert, .provisional])) == true else {
            return
        }
        let content = UNMutableNotificationContent()
        content.title = "VitalStream"
        content.body = text
        try? await center.add(UNNotificationRequest(identifier: identifier, content: content, trigger: nil))
    }
}
