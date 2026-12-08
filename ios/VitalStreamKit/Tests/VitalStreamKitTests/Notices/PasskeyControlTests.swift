import Foundation
import Testing
@testable import VitalStreamKit

/// The pinned phone lists and removes the account's passkeys; refusals come back as their own errors, and another
/// device sees no list. Security notices stay new on the phone even when the web marked them read.
struct PasskeyControlTests {
    private final class Server: DeviceRequesting {
        let answers: Locked<[String: Result<Data, any Error>]>
        let removed = Locked([String]())

        init(_ answers: [String: Result<Data, any Error>]) {
            self.answers = Locked(answers)
        }

        func send(_ path: String, method: String, body: Data?) async throws -> Data {
            if method == "DELETE" {
                removed.withLock { $0.append(path) }
            }
            guard let answer = answers.withLock({ $0["\(method) \(path)"] }) else {
                throw APIError.status(404)
            }
            return try answer.get()
        }
    }

    @Test func thePhoneListsAndRemoves_AndHearsWhyNot() async throws {
        let id = UUID()
        let listed = #"[{"id":"\#(id.uuidString)","createdAt":"2026-12-08T10:00:00.123+00:00","hint":"a1b2c3d4"}]"#
        let other = UUID()
        let server = Server([
            "GET sync/v1/passkeys": .success(Data(listed.utf8)),
            "DELETE sync/v1/passkeys/\(id.uuidString.lowercased())": .success(Data()),
            "DELETE sync/v1/passkeys/\(other.uuidString.lowercased())": .failure(DeviceSessionError.conflict),
        ])
        let control = PasskeyControl(device: server)
        let passkeys = try await control.list()
        #expect(passkeys.map(\.id) == [id] && passkeys[0].added != nil)
        try await control.remove(id)
        await #expect(throws: PasskeyControlError.lastOne) { try await control.remove(other) }
        await #expect(throws: PasskeyControlError.notFound) { try await control.remove(UUID()) }

        let stranger = PasskeyControl(device: Server(["GET sync/v1/passkeys": .failure(APIError.status(403))]))
        #expect(try await stranger.list().isEmpty)
    }

    @MainActor
    @Test func securityNoticesStayNewOnThePhoneThoughTheWebReadThem() {
        let center = NoticeCenter(source: DemoNoticeSource(), log: SeenNotices())
        let removed = NoticeItem(id: UUID(), kind: "PasskeyRemoved", createdAt: Date(), read: true)
        let changed = NoticeItem(id: UUID(), kind: "PassphraseChanged", createdAt: Date(), read: true)
        #expect(center.isUnread(removed))
        #expect(!center.isUnread(changed))
    }
}
