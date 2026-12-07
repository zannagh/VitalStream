import Foundation

/// The answer of `GET /sync/v1/phone-move/samples`: every listed group and epoch that holds stored data, and the newest
/// stored record of each (vector `vs1/move-samples.json`).
public struct PhoneMoveTestAnswer: Decodable, Sendable {
    public let epochs: [PhoneMoveTestEpoch]
    public let records: [PhoneMoveTestRecord]
}
