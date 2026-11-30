import Foundation

/// What a data key is bound to: its user, its group and the group key's epoch. The HPKE `info` of the sealed data key is
/// `canon("VS1", "dek", user_id, group, group_epoch)`.
public struct DataKeyContext: Equatable, Sendable {
    public let userId: UUID
    public let group: String
    public let groupEpoch: Int64

    public init(userId: UUID, group: String, groupEpoch: Int64) {
        self.userId = userId
        self.group = group
        self.groupEpoch = groupEpoch
    }

    public func hpkeInfo() throws -> Data {
        guard VS1TypeGroups.groups.contains(group) else {
            throw VS1Error.unknownGroup
        }
        return try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.dataKeyLabel)
            try writer.add(userId)
            try writer.addASCII(group)
            try writer.add(groupEpoch)
        }
    }
}
