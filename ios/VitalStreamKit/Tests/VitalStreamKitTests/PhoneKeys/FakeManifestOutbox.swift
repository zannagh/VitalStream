import Foundation

@testable import VitalStreamKit

final class FakeManifestOutbox: PhoneManifestOutbox {
    private(set) var saved: Data?
    var failsToSave = false

    func load() throws -> Data? {
        saved
    }

    func save(_ signed: Data) throws {
        if failsToSave {
            throw VectorError.missing
        }
        saved = signed
    }
}
