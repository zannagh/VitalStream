import Foundation

/// One member sample inside a correlation's payload: which sample it is, and its value. Sealed with the payload, so the
/// server sees none of it.
public struct CorrelationMember: Equatable, Sendable, Codable {
    public var uuid: UUID
    public var type: String
    /// A quantity's value in `unit`, or a category's integer value.
    public var value: Double?
    public var unit: String?
    /// The system's description of a quantity in a unit the app does not know.
    public var quantityText: String?

    public init(uuid: UUID, type: String, value: Double? = nil, unit: String? = nil, quantityText: String? = nil) {
        self.uuid = uuid
        self.type = type
        self.value = value
        self.unit = unit
        self.quantityText = quantityText
    }
}
