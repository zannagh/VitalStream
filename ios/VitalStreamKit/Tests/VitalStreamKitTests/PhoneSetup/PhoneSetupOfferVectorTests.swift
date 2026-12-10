import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/setup-qr.json`: the phone reads the setup QR exactly as the server writes it, and refuses the rest.
struct PhoneSetupOfferVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/setup-qr.json")
    }

    @Test func acceptedQRsRead() throws {
        let entries = try vector["accepted"].array
        #expect(entries.count == 3)
        for entry in entries {
            let offer = try PhoneSetupOffer(parsing: try entry["payload"].string)
            #expect(offer.server.origin == (try entry["server"].string))
            #expect(offer.accountId == (try entry["account"].uuid))
            #expect(offer.code == (try entry["code"].hex))
            #expect(offer.queueSigningKeyFingerprint == (try entry["qsk"].hex))
            #expect(Base64URL.decode(offer.codeText) == offer.code)
            #expect("\(offer)" == "PhoneSetupOffer")
        }
    }

    @Test func refusedQRsAreRefused() throws {
        let entries = try vector["refused"].array
        #expect(entries.count == 21)
        for entry in entries {
            let name = try entry["name"].string
            let text = try entry["payload"].string
            #expect(throws: BrowserReaderOfferError.malformed, "\(name)") { try PhoneSetupOffer(parsing: text) }
        }
    }

    /// The confirm screen says when the QR's server is not the one the person chose before scanning.
    @Test func theProposalNamesAChosenServerThatDiffers() throws {
        let offer = try PhoneSetupOffer(parsing: try vector["accepted"].array[0]["payload"].string)
        let same = try PhoneSetupProposal(offer: offer, chosenServer: ServerAddress("vitalstream.example"))
        #expect(same.mismatch == nil)
        #expect(try PhoneSetupProposal(offer: offer).mismatch == nil)
        #expect(same.queueSigningWords.count == 8)
        #expect(same.host == "vitalstream.example")

        let other = try PhoneSetupProposal(offer: offer, chosenServer: ServerAddress("https://health.example.org"))
        #expect(other.mismatch?.code == "vitalstream.example")
        #expect(other.mismatch?.chosen == "health.example.org")
        let port = try PhoneSetupProposal(offer: offer, chosenServer: ServerAddress("https://vitalstream.example:8443"))
        #expect(port.mismatch?.code == "https://vitalstream.example")
        #expect(port.mismatch?.chosen == "https://vitalstream.example:8443")
    }
}
