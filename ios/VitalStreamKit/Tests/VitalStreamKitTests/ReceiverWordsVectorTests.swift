import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/receiver-words.json`: the phone shows the same eight words for a receiver key as the clients print.
struct ReceiverWordsVectorTests {
    @Test func everyKeyHasThePublishedWords() throws {
        let vectors = try VectorFile.load("vs1/receiver-words.json")
        let keys = try vectors["keys"].array
        #expect(!keys.isEmpty)
        for key in keys {
            let publicKey = try key["public_key"].hex
            let fingerprint = try Fingerprint.of(publicKey, role: .apiReceiver)
            #expect(fingerprint == (try key["fingerprint"].hex))
            #expect(try FingerprintWords.words(for: fingerprint) == (try key["words"].array.map { try $0.string }))
        }
    }
}
