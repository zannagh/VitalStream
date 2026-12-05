import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/phone-pin.json`, shared with the server.
struct PhoneManifestPinCodecTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/phone-pin.json")
    }

    @Test func acceptedEncodeAndDecodeAsPublished() throws {
        let entries = try vector["accepted"].array
        #expect(entries.count == 2)
        for entry in entries {
            let pin = try PhoneManifestReader.pin(entry)
            let encoded = try entry["encoded"].hex
            #expect(try PhoneManifestPinCodec.encode(pin) == encoded)
            #expect(try PhoneManifestPinCodec.decode(encoded) == pin)
        }
    }

    @Test func refusedAreNotDecoded() throws {
        let entries = try vector["refused"].array
        #expect(entries.count == 10)
        for entry in entries {
            let name = try entry["name"].string
            let encoded = try entry["encoded"].hex
            #expect(throws: VS1Error.self, "\(name)") { try PhoneManifestPinCodec.decode(encoded) }
        }
    }
}
