import Foundation
@testable import VitalStreamKit

/// Stands in for device-owner authentication.
@MainActor
final class StubAuthorizers: OwnerAuthenticating {
    var ownerAllows = true
    private(set) var ownerPrompts = 0

    func authenticate(reason: String) async -> Bool {
        ownerPrompts += 1
        return ownerAllows
    }
}
