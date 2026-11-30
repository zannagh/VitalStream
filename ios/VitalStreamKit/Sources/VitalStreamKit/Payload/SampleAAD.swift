import Foundation

/// The plaintext fields a sample payload is bound to. The AAD is
/// `canon("VS1", "sample", user_id, group, sample_uuid, type, start_us, end_us, source_id, payload_version,
/// data_key_commit_tag)`; group and commit tag come from the data key. Times are microseconds since the Unix epoch, UTC,
/// truncated before sealing so the server stores exactly these values.
public struct SampleAAD: Equatable, Sendable {
    public let userId: UUID
    public let sampleUUID: UUID
    public let type: String
    public let startMicros: Int64
    public let endMicros: Int64
    public let sourceId: UUID
    public let payloadVersion: Int32

    public init(
        userId: UUID,
        sampleUUID: UUID,
        type: String,
        startMicros: Int64,
        endMicros: Int64,
        sourceId: UUID,
        payloadVersion: Int32
    ) {
        self.userId = userId
        self.sampleUUID = sampleUUID
        self.type = type
        self.startMicros = startMicros
        self.endMicros = endMicros
        self.sourceId = sourceId
        self.payloadVersion = payloadVersion
    }

    public func encoded(group: String, dataKeyCommitTag: Data) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.sampleLabel)
            try writer.add(userId)
            try writer.addASCII(group)
            try writer.add(sampleUUID)
            try writer.addASCII(type)
            try writer.add(startMicros)
            try writer.add(endMicros)
            try writer.add(sourceId)
            try writer.add(Int64(payloadVersion))
            try writer.add(dataKeyCommitTag)
        }
    }
}
