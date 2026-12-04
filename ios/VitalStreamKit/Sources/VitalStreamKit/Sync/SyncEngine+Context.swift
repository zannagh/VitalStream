import Foundation

extension SyncEngine {
    static let contextGroups = ["location", "device"]

    static func listsContextGroups(_ manifest: KeyManifest) -> Bool {
        contextGroups.allSatisfy { manifest.groupKey(for: $0) != nil }
    }

    /// The signed manifest lists the location and device keys only while the owner has context data on for the
    /// account: the phone records and sends nothing of it otherwise. A run that was given up on says nothing, and its
    /// report takes effect only while this run waits for it (`ContextSwitchReport`).
    func noteContextSwitch(_ manifest: KeyManifest, for record: PairingRecord, lease token: UUID) async throws {
        try lease.holding(token) {}
        let report = ContextSwitchReport(
            allowed: Self.listsContextGroups(manifest), lease: lease, token: token,
            isPaired: { (try? pairing()) == record })
        await Deadline.atMost(Self.notifyLimit, wait: contextWait) { [onContextAllowed] in await onContextAllowed(report) }
        report.close()
    }
}
