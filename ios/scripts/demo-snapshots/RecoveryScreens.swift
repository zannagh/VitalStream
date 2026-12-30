import CryptoKit
import SwiftUI
@testable import VitalStreamKit

/// The screens of a recovery that gets no answer, is left, is set aside or continued, on made-up entries.
@MainActor
struct SnapshotRecovery: View {
    static let screens = [
        "recovery-offline", "recovery-no-answer", "recovery-server-error", "recovery-unknown",
        "recovery-this-phone", "recovery-sent-no-answer", "recovery-restarted-no-answer", "recovery-leave", "recovery-set-aside", "recovery-start", "recovery-start-keys", "recovery-over-keys", "recovery-delete",
        "recovery-settings", "recovery-handover",
    ]
    /// What the patched copy of the recovery screen shows instead of asking a server.
    static var look = RecoveryLook.waiting
    /// The opened kit the copy starts with.
    static var prepared: PhoneRecoveryPrepared?

    private static let host = "health.example.org"
    private static let account = UUID()
    private static let start = Date(timeIntervalSince1970: 1_798_000_000)

    let name: String
    private let store = SnapshotState.entryStore()
    private let recovery = Self.entry(keysOnly: false)
    private let keys = Self.entry(keysOnly: true)

    init(name: String) {
        self.name = name
        if name != "recovery-handover" {
            store.setAside = name == "recovery-start-keys" ? [recovery, keys] : [recovery]
        }
        switch name {
        case "recovery-offline": Self.look = .obstacle(.offline)
        case "recovery-server-error": Self.look = .obstacle(.serverError)
        case "recovery-unknown": Self.look = .obstacle(.unknownDevice(accessMayHaveEnded: true))
        case "recovery-restarted-no-answer": Self.look = .sentWithoutAnswer
        case "recovery-this-phone": Self.look = .obstacle(.thisPhone)
        case "recovery-sent-no-answer":
            Self.look = .enterKit
            Self.prepared = try? Self.openedKit()
            store.unansweredSend = Self.record.deviceId
            store.failedSend = Self.record.deviceId
        default: Self.look = .obstacle(.noAnswer)
        }
        if Self.showsRecovery(name) {
            // Here and not later: a change of the store while it is shown would build this view, and the store, anew.
            store.state = .recovering(Self.record)
        }
        SnapshotEntry.bottom = name.hasPrefix("recovery-start")
        store.recoveryMemory.answered(Self.record.deviceId, at: Date().addingTimeInterval(-86_400), refused: false)
    }

    var body: some View {
        screen.environment(store)
    }

    @ViewBuilder
    private var screen: some View {
        switch name {
        case "recovery-leave": LeaveRecoveryView(leaveCase: .nothingSent, host: Self.host)
        case "recovery-set-aside": LeaveRecoveryView(leaveCase: .possiblySent, host: Self.host)
        case "recovery-over-keys": ContinueOverKeysView(entry: recovery)
        case "recovery-delete": DeleteSetAsideView(entry: recovery)
        case "recovery-start", "recovery-start-keys": titled("VitalStream") { SnapshotEntryView {} }
        case "recovery-settings": titled("Settings") { Form { SetAsideSection(canContinue: false) } }
        case "recovery-handover": handover
        case "recovery-sent-no-answer":
            titled("VitalStream") { SnapshotRecoveryView(record: Self.record) }
                .task {
                    try? await Task.sleep(for: .seconds(1))
                    Self.scrollToBottom()
                }
        default:
            titled("VitalStream") { SnapshotRecoveryView(record: Self.record) }
        }
    }

    /// Whether `name` is a state of the recovery screen, not a page of its own.
    private static func showsRecovery(_ name: String) -> Bool {
        ["offline", "no-answer", "server-error", "unknown", "this-phone", "sent-no-answer", "restarted-no-answer"]
            .contains { name == "recovery-\($0)" }
    }

    // The form scrolls in a UIKit view that SwiftUI does not hand out.
    private static func scrollToBottom() {
        func find(_ view: UIView) -> UIScrollView? {
            (view as? UIScrollView) ?? view.subviews.lazy.compactMap(find).first
        }
        let windows = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.flatMap(\.windows)
        guard let form = windows.lazy.compactMap(find).first else { return }
        // Twice: rows below the edge get their real height only when they come into view.
        for _ in 0..<2 {
            let bottom = form.contentSize.height + form.adjustedContentInset.bottom - form.bounds.height
            form.setContentOffset(CGPoint(x: 0, y: max(bottom, -form.adjustedContentInset.top)), animated: false)
            form.layoutIfNeeded()
        }
    }

    private var handover: some View {
        let session = PhoneHandoffSession(server: "https://\(Self.host)", accountId: Self.account, deviceId: UUID())
        return OldPhoneHandoffView(
            offer: session.offer, sender: PhoneHandoffSender(device: store.deviceSession, userId: Self.account))
    }

    private func titled<Content: View>(_ title: String, @ViewBuilder _ content: () -> Content) -> some View {
        NavigationStack {
            content().navigationTitle(title).navigationBarTitleDisplayMode(.inline)
        }
    }

    /// A kit of made-up keys, never sent anywhere.
    private static func openedKit() throws -> PhoneRecoveryPrepared {
        let plan = try PhoneMovePlan.genesis(userId: account, phoneId: record.deviceId)
        let pin = PhoneManifestPin(
            userId: account, identityKey: Data(), keyEpoch: 1, counter: 1, signedAtMs: 0, manifestHash: Data(),
            phone: plan.manifest.phones[0], groups: [], listed: [], grants: [], recent: [], notBeforeMs: nil, usedKeys: [])
        return PhoneRecoveryPrepared(
            oldSigned: Data(), oldPin: pin, recoveryId: UUID(), plan: plan, keyChange: KeyChangeSigner(key: .init()),
            code: plan.keys.recoveryCode)
    }

    private static let record = PairingRecord(
        server: ServerAddress("https://\(host)")!, deviceId: UUID(), identityKeyFingerprint: Data(),
        queueSigningKeyFingerprint: Data([7]), pairedAt: start, accountId: account, awaitsRecovery: true)

    private static func entry(keysOnly: Bool) -> SetAsideRecovery {
        let credentials = ParkedCredentials(
            pairing: try! JSONEncoder().encode(record), deviceKey: Data(), deviceSecret: Data(), pendingSecret: nil,
            pendingAcknowledged: nil)
        return SetAsideRecovery(id: UUID(), ParkedRecovery(
            parkedAtMs: Int64(start.timeIntervalSince1970 * 1000), generation: 1, accountId: account,
            credentials: keysOnly ? nil : credentials, slot: nil, keys: nil, server: record.server))
    }
}
