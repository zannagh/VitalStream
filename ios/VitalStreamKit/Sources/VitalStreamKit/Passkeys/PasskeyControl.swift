import Foundation

/// The account's passkeys from its pinned phone, which decides about them while it holds the keys (docs/phone-keys.md,
/// passkeys): `list` shows them, `remove` removes one and ends its sessions on the server. The app asks for Face ID before
/// `remove`. Another device, or an account whose keys are on the server, gets an empty list.
public struct PasskeyControl: Sendable {
    static let path = "sync/v1/passkeys"
    private let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    public func list() async throws -> [PhonePasskey] {
        do {
            return try JSONDecoder().decode([PhonePasskey].self, from: try await device.send(Self.path, method: "GET", body: nil))
        } catch APIError.status(403), APIError.status(404) {
            return []
        }
    }

    public func remove(_ id: UUID) async throws {
        do {
            _ = try await device.send("\(Self.path)/\(id.uuidString.lowercased())", method: "DELETE", body: nil)
        } catch DeviceSessionError.conflict, APIError.status(409) {
            throw PasskeyControlError.lastOne
        } catch APIError.status(403) {
            throw PasskeyControlError.notThePhone
        } catch APIError.status(404) {
            throw PasskeyControlError.notFound
        }
    }
}
