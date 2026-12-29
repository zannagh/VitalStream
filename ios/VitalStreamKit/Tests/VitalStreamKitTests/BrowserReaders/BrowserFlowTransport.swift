import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

final class BrowserFlowTransport: DeviceRequesting {
    enum Reply: Sendable, Equatable { case accept, loseReply, unreachable, refused(String) }
    let server: FakeMoveServer
    let offer: BrowserReaderOffer
    let nowMs: Int64
    let reply = Locked(Reply.accept)
    let requestState = Locked("pending")
    let requestExpired = Locked(false)
    let listUnavailable = Locked(false)
    let stopped = Locked(false)
    let calls = Locked([String]())
    let uploads = Locked([Data]())
    let reader = Locked<BrowserGrant?>(nil)
    let competingManifest = Locked<Data?>(nil)

    init(server: FakeMoveServer, offer: BrowserReaderOffer, nowMs: Int64) {
        (self.server, self.offer, self.nowMs) = (server, offer, nowMs)
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        calls.withLock { $0.append("\(method) \(path)") }
        switch (method, path) {
        case ("GET", "sync/v1/browser-grants/requests/\(offer.requestId.uuidString.lowercased())"):
            return try requestBody()
        case ("GET", "sync/v1/browser-grants"):
            return try readerList()
        case ("POST", "sync/v1/browser-grants"):
            return try takeGrant(try #require(body), readingRefusal: false)
        case ("POST", "sync/v1/phone-manifest"):
            return try takeManifests(try #require(body), readingRefusal: false)
        default:
            if path.hasPrefix("sync/v1/phone-manifest/chain?after="),
               let counter = Int64(path.split(separator: "=").last ?? "") {
                let chain = try server.storedManifests.withLock { all in
                    try all.filter { try SignedPhoneManifest(parsing: $0).manifest.counter > counter }
                }
                return try JSONEncoder().encode(Chain(manifests: chain, headCounter: server.headCounter.withLock { $0 }))
            }
            return try await server.send(path, method: method, body: body)
        }
    }

    func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        if path == "sync/v1/phone-manifest", method == "POST" {
            return try takeManifests(try #require(body), readingRefusal: true)
        }
        if path == "sync/v1/browser-grants", method == "POST" {
            calls.withLock { $0.append("\(method) \(path)") }
            return try takeGrant(try #require(body), readingRefusal: true)
        }
        return try await send(path, method: method, body: body)
    }

    private struct Chain: Encodable {
        let manifests: [Data]
        let headCounter: Int
    }

    private func requestBody() throws -> Data {
        try JSONSerialization.data(withJSONObject: [
            "requestId": offer.requestId.uuidString, "publicKey": offer.publicKey.base64EncodedString(),
            "secretHash": Data(SHA256.hash(data: offer.secret)).base64EncodedString(),
            "state": requestState.withLock { $0 }, "browser": "Firefox on macOS", "createdAtMs": nowMs - 60_000,
            "expiresAtMs": nowMs + (requestExpired.withLock { $0 } ? -1 : 840_000),
        ])
    }

    private func takeManifests(_ body: Data, readingRefusal: Bool) throws -> Data {
        if let competing = competingManifest.withLock({ bytes in defer { bytes = nil }; return bytes }) {
            _ = try server.takeManifests(JSONEncoder().encode(["manifests": [competing]]), readingRefusal: true)
            server.headCounter.withLock { $0 += 1 }
        }
        let manifests = try JSONDecoder().decode([String: [Data]].self, from: body)["manifests"] ?? []
        let stored = server.storedManifests.withLock { $0 }
        if let first = manifests.first(where: { !stored.contains($0) }) {
            let manifest = try SignedPhoneManifest(parsing: first).manifest
            guard manifest.previousHash == server.head.withLock({ $0 }) else {
                throw FakeRefusal.intake("BrokenChain").surfaced(readingRefusal: readingRefusal)
            }
        }
        defer {
            if let newest = server.storedManifests.withLock({ $0.last }),
               let parsed = try? SignedPhoneManifest(parsing: newest) {
                server.headCounter.withLock { $0 = Int(parsed.manifest.counter) }
            }
        }
        return try server.takeManifests(body, readingRefusal: readingRefusal)
    }

    private func takeGrant(_ body: Data, readingRefusal: Bool) throws -> Data {
        if reply.withLock({ $0 }) == .unreachable { throw URLError(.cannotConnectToHost) }
        uploads.withLock { $0.append(body) }
        let result = reply.withLock { $0 }
        if case .refused(let reason) = result { throw FakeRefusal.intake(reason).surfaced(readingRefusal: readingRefusal) }
        let upload = try JSONDecoder().decode(BrowserApproval.Upload.self, from: body)
        let manifest = try latestManifest()
        let grant = try BrowserGrantVerifier.verify(
            upload.grant, userId: FakeSyncServer.userId, identityKey: manifest.identityKey, nowMs: nowMs)
        #expect(manifest.grants.contains(.init(grantId: grant.grantId, hash: Data(SHA256.hash(data: upload.grant)))))
        #expect(upload.requestId == offer.requestId)
        #expect(upload.secret == offer.secret)
        #expect(grant.receiverKey == offer.publicKey)
        reader.withLock { $0 = grant }
        requestState.withLock { $0 = "granted" }
        if result == .loseReply { throw URLError(.networkConnectionLost) }
        return Data()
    }

    private func readerList() throws -> Data {
        if listUnavailable.withLock({ $0 }) { throw URLError(.notConnectedToInternet) }
        guard let grant = reader.withLock({ $0 }),
              try latestManifest().grants.contains(where: { $0.grantId == grant.grantId }) else { return Data("[]".utf8) }
        let format = Date.ISO8601FormatStyle(includingFractionalSeconds: true)
        let date = CredentialGrantBuilder.date(grant.issuedAtMs).formatted(format)
        return try JSONSerialization.data(withJSONObject: [[
            "id": grant.grantId.uuidString, "groups": grant.groups.map(\.group), "createdAt": date,
            "expiresAt": CredentialGrantBuilder.date(grant.expiresAtMs).formatted(format),
            "stoppedAt": stopped.withLock { $0 } ? date as Any : NSNull(),
        ]])
    }

    private func latestManifest() throws -> PhoneManifest {
        try SignedPhoneManifest(parsing: #require(server.storedManifests.withLock { $0.last })).manifest
    }
}
