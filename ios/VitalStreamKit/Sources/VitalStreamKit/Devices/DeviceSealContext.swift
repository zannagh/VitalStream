import Foundation

/// What a payload sealed to this device is bound to. HPKE `info = canon("VS1", "device", user_id, device_id, item_id)`;
/// for a write-queue item, `item_id` is the write id.
public struct DeviceSealContext: Equatable, Sendable {
    public let userId: UUID
    public let deviceId: UUID
    public let itemId: UUID

    public init(userId: UUID, deviceId: UUID, itemId: UUID) {
        self.userId = userId
        self.deviceId = deviceId
        self.itemId = itemId
    }

    public func hpkeInfo() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.deviceLabel)
            try writer.add(userId)
            try writer.add(deviceId)
            try writer.add(itemId)
        }
    }
}
