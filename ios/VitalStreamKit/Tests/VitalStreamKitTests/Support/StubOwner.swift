@testable import VitalStreamKit

@MainActor
final class StubOwner: OwnerAuthenticating {
    var allows = true

    func authenticate(reason: String) async -> Bool {
        allows
    }
}
