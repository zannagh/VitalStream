import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/recovery-qr.json`: the phone reads the recovery QR exactly as the server writes it, refuses the rest,
/// and never takes a recovery QR for a setup QR or the other way round.
struct RecoveryOfferVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/recovery-qr.json")
    }

    @Test func acceptedQRsRead() throws {
        let entries = try vector["accepted"].array
        #expect(entries.count == 3)
        for entry in entries {
            let text = try entry["payload"].string
            let offer = try PhoneSetupOffer(parsing: text, type: PhoneSetupOffer.recoveryType)
            #expect(offer.server.origin == (try entry["server"].string))
            #expect(offer.accountId == (try entry["account"].uuid))
            #expect(offer.code == (try entry["code"].hex))
            #expect(offer.queueSigningKeyFingerprint == (try entry["qsk"].hex))
            #expect(Base64URL.decode(offer.codeText) == offer.code)
            #expect(throws: BrowserReaderOfferError.malformed) { try PhoneSetupOffer(parsing: text) }
        }
    }

    @Test func refusedQRsAreRefused() throws {
        let entries = try vector["refused"].array
        #expect(entries.count == 14)
        for entry in entries {
            let name = try entry["name"].string
            let text = try entry["payload"].string
            #expect(throws: BrowserReaderOfferError.malformed, "\(name)") {
                try PhoneSetupOffer(parsing: text, type: PhoneSetupOffer.recoveryType)
            }
        }
    }
}
