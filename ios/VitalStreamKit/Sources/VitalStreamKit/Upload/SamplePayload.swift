import Foundation

/// Version 1 of a sample's plaintext, JSON that is padded and sealed. Values, units, names and metadata live only here;
/// the server sees none of them.
public struct SamplePayload: Equatable, Sendable, Codable {
    public static let version: Int32 = 1

    public var kind: SampleKind
    /// A quantity's value in `unit`, or a category's integer value.
    public var value: Double?
    public var unit: String?
    /// The system's description of a quantity in a unit the app does not know.
    public var quantityText: String?
    public var workoutActivityType: UInt?
    public var durationSeconds: Double?
    public var sourceName: String?
    public var sourceBundleId: String?
    public var metadata: [String: String]?
    /// A correlation's member samples, in the order of their type names.
    public var members: [CorrelationMember]?
    /// How many members the record leaves out because there were more than the app keeps.
    public var membersOmitted: Int?

    public init(
        kind: SampleKind,
        value: Double? = nil,
        unit: String? = nil,
        quantityText: String? = nil,
        workoutActivityType: UInt? = nil,
        durationSeconds: Double? = nil,
        sourceName: String? = nil,
        sourceBundleId: String? = nil,
        metadata: [String: String]? = nil,
        members: [CorrelationMember]? = nil,
        membersOmitted: Int? = nil
    ) {
        self.kind = kind
        self.value = value
        self.unit = unit
        self.quantityText = quantityText
        self.workoutActivityType = workoutActivityType
        self.durationSeconds = durationSeconds
        self.sourceName = sourceName
        self.sourceBundleId = sourceBundleId
        self.metadata = metadata
        self.members = members
        self.membersOmitted = membersOmitted
    }

    func encoded() throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        encoder.nonConformingFloatEncodingStrategy = .convertToString(
            positiveInfinity: "inf", negativeInfinity: "-inf", nan: "nan")
        return try encoder.encode(self)
    }
}
