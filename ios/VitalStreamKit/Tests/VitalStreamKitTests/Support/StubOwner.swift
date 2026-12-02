@testable import VitalStreamKit

@MainActor
final class StubOwner: OwnerAuthenticating {
    var allows = true

    func authenticate(reason: String) async -> Bool {
        allows
    }
}

/// An owner whose answer takes a moment in which the app can change under it.
@MainActor
final class HookedOwner: OwnerAuthenticating {
    var during: (() -> Void)?

    func authenticate(reason: String) async -> Bool {
        during?()
        return true
    }
}
