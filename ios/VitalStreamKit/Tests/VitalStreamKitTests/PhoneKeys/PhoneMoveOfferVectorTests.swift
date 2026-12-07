import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/move-qr.json`, written by the server's web page.
struct PhoneMoveOfferVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/move-qr.json")
    }

    @Test func acceptedQRsRead() throws {
        for entry in try vector["accepted"].array {
            let offer = try PhoneMoveOffer(parsing: try entry["payload"].string)
            #expect(offer.server == (try entry["server"].string))
            #expect(offer.accountId == (try entry["account"].uuid))
            #expect(offer.moveId == (try entry["move"].uuid))
            #expect(offer.code == (try entry["code"].hex))
            try offer.requireFor(server: try entry["server"].string, account: try entry["account"].uuid)
            #expect(throws: BrowserReaderOfferError.otherAccount) { try offer.requireFor(server: offer.server, account: UUID()) }
            #expect(throws: BrowserReaderOfferError.otherServer) {
                try offer.requireFor(server: "https://other.example", account: offer.accountId)
            }
        }
    }

    @Test func refusedQRsAreRefused() throws {
        let entries = try vector["refused"].array
        #expect(entries.count == 16)
        for entry in entries {
            let name = try entry["name"].string
            let text = try entry["payload"].string
            #expect(throws: BrowserReaderOfferError.malformed, "\(name)") { try PhoneMoveOffer(parsing: text) }
        }
    }
}
