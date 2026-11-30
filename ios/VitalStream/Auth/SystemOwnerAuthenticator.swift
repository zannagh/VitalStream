import LocalAuthentication
import VitalStreamKit

/// Face ID, Touch ID or the passcode. Without a passcode on the iPhone it refuses.
@MainActor
final class SystemOwnerAuthenticator: OwnerAuthenticating {
    func authenticate(reason: String) async -> Bool {
        let context = LAContext()
        return (try? await context.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason)) ?? false
    }
}
