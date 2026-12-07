import Foundation

/// A group and epoch that holds stored data, as the test read lists it.
public struct PhoneMoveTestEpoch: Decodable, Hashable, Sendable {
    public let group: String
    public let groupEpoch: Int64
}
