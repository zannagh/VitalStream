import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Before the phone signs a grant: the request fetched and matched to the QR, and the owner authenticated right before.
@MainActor
struct BrowserApprovalGateTests {
    private let offer: BrowserReaderOffer

    init() throws {
        let entry = try VectorFile.load("vs1/browser-qr.json")["accepted"].array[0]
        offer = try BrowserReaderOffer(parsing: try entry["payload"].string)
    }

    private func request(state: String = "pending", key: Data? = nil, secret: Data? = nil, id: UUID? = nil) -> BrowserRequestView {
        BrowserRequestView(
            requestId: id ?? offer.requestId, state: state, publicKey: key ?? offer.publicKey,
            secretHash: Data(SHA256.hash(data: secret ?? offer.secret)), createdAtMs: 1_796_000_000_000, expiresAtMs: 1_796_000_600_000,
            browser: "Firefox on macOS")
    }

    private func gate(_ answer: BrowserRequestView?, owner: StubOwner = StubOwner()) -> BrowserApprovalGate {
        BrowserApprovalGate(fetch: { _ in answer }, owner: owner)
    }

    @Test func aMatchingPendingRequestIsShown() async throws {
        #expect(try await gate(request()).check(offer) == request())
    }

    @Test func aRequestThatDoesNotMatchTheQRIsRefusedBeforeAnythingIsShown() async {
        let cases: [(BrowserRequestView?, BrowserRequestMismatch)] = [
            (nil, .notFound),
            (request(state: "granted"), .notPending),
            (request(state: "expired"), .notPending),
            (request(key: Data(repeating: 7, count: 32)), .otherKey),
            (request(secret: Data(repeating: 1, count: 16)), .otherSecret),
            (request(id: UUID()), .otherRequest),
        ]
        for (answer, mismatch) in cases {
            await #expect(throws: mismatch) { _ = try await gate(answer).check(offer) }
        }
    }

    @Test func nothingIsSignedWithoutTheOwner_orOnceTheRequestNoLongerWaits() async throws {
        let signed = Locked(0)
        let refusing = StubOwner()
        refusing.allows = false
        await #expect(throws: BrowserApprovalNotAuthenticated()) {
            try await gate(request(), owner: refusing).approve(offer) { signed.withLock { $0 += 1 } }
        }
        await #expect(throws: BrowserRequestMismatch.notPending) {
            try await gate(request(state: "granted")).approve(offer) { signed.withLock { $0 += 1 } }
        }
        #expect(signed.withLock { $0 } == 0)

        try await gate(request()).approve(offer) { signed.withLock { $0 += 1 } }
        #expect(signed.withLock { $0 } == 1)
    }

    @Test func theRequestIsReadFromTheServersAnswer() throws {
        let json = #"{"requestId":"\#(offer.requestId)","state":"pending","publicKey":"\#(offer.publicKey.base64EncodedString())","secretHash":"\#(Data(SHA256.hash(data: offer.secret)).base64EncodedString())","createdAtMs":1796000000000,"expiresAtMs":1796000600000,"browser":"Safari on iPhone"}"#
        let view = try ServerJSON.decoder().decode(BrowserRequestView.self, from: Data(json.utf8))
        try BrowserApprovalGate.verify(view, against: offer)
        #expect(view.browser == "Safari on iPhone")
        #expect(view.createdAt == Date(timeIntervalSince1970: 1_796_000_000))
    }
}
