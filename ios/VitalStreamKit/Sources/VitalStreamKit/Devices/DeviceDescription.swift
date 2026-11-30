import Foundation

/// What the phone tells the server about itself: model and OS version as short printable ASCII (the server refuses
/// anything else).
public struct DeviceDescription: Equatable, Sendable {
    static let maxLength = 64

    public let model: String
    public let osVersion: String

    public init(model: String, osVersion: String) {
        self.model = Self.clean(model, fallback: "iPhone")
        self.osVersion = Self.clean(osVersion, fallback: "iOS")
    }

    static func clean(_ text: String, fallback: String) -> String {
        let printable = text.unicodeScalars.filter { (0x20...0x7E).contains($0.value) }
        let trimmed = String(String.UnicodeScalarView(printable)).trimmingCharacters(in: .whitespaces)
        let short = String(trimmed.prefix(maxLength))
        return short.isEmpty ? fallback : short
    }
}
