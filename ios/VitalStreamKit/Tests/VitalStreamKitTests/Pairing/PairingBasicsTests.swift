import Foundation
import Testing
@testable import VitalStreamKit

/// The pieces pairing builds on: server addresses, the fingerprint words, the credential's shape.
struct PairingBasicsTests {
    @Test(arguments: [
        "http://health.example.org", "https://user@health.example.org", "https://health.example.org/path",
        "https://health.example.org?a=1", "https://hеalth.example.org", "https://h%C3%A9.example.org", "",
    ])
    func refusesOtherServers(_ server: String) {
        #expect(ServerAddress(server) == nil)
    }

    @Test func originsMatchTheServersSpelling() {
        #expect(ServerAddress("HTTPS://A.Test:443/")?.origin == "https://a.test")
        #expect(ServerAddress("a.test:8443")?.origin == "https://a.test:8443")
        #expect(ServerAddress("a.test") == ServerAddress("https://a.test:443"))
    }

    @Test func theWordlistIsTheServersFile() throws {
        let server = try VectorFile.repositoryFile("src/VitalStream.Authentication/Passphrases/eff-large-wordlist.txt")
        #expect(try Data(contentsOf: try #require(FingerprintWords.bundledFile)) == server)
    }

    @Test func fingerprintWordsMatchTheSharedVector() throws {
        let cases = try VectorFile.load("vs1/fingerprint-words.json")["cases"].array
        #expect(cases.count == 3)
        for entry in cases {
            let words = try entry["words"].array.map { try $0.string }
            #expect(try FingerprintWords.words(for: try entry["fingerprint"].hex) == words)
        }
        #expect(throws: VS1Error.unacceptableKey) {
            try FingerprintWords.words(for: Data(count: 31))
        }
    }

    @Test func theCredentialHasTheServersShape() throws {
        let secret = try #require(DeviceSecret(bytes: Data(repeating: 0xff, count: 32)))
        let id = try #require(UUID(uuidString: "00112233-4455-6677-8899-AABBCCDDEEFF"))
        #expect(secret.credential(deviceId: id) == "vsd_00112233445566778899aabbccddeeff_" + String(repeating: "_", count: 42) + "8")
        #expect(DeviceDescription(model: "iPhone18,1\n📱", osVersion: "") == DeviceDescription(model: "iPhone18,1", osVersion: "iOS"))
        #expect(DeviceDescription(model: "  iPhone18,1 \u{7F}", osVersion: "27.0").model == "iPhone18,1")
        #expect(DeviceDescription(model: String(repeating: "x", count: 80), osVersion: "\t").model.count == 64)
        #expect(DeviceDescription(model: "📱", osVersion: "\t").osVersion == "iOS")
    }
}
