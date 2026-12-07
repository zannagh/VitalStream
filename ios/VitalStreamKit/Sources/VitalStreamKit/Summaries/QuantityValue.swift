import Foundation

/// One quantity sample's start and value, in the unit raw samples of its type carry.
public struct QuantityValue: Equatable, Sendable {
    public let startMicros: Int64
    public let value: Double
    public let unit: String

    public init(startMicros: Int64, value: Double, unit: String) {
        self.startMicros = startMicros
        self.value = value
        self.unit = unit
    }
}
