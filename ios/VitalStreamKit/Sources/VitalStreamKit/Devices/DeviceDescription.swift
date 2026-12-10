import Foundation

/// The phone as the server is told about it: its model and OS version, each as at most 64 printable ASCII characters
/// (the server refuses anything else), with a plain fallback when nothing usable is left.
public struct DeviceDescription: Equatable, Sendable {
    static let maxLength = 64

    public let model: String
    public let osVersion: String

    public init(model: String, osVersion: String) {
        self.model = Self.clean(model, fallback: "iPhone")
        self.osVersion = Self.clean(osVersion, fallback: "iOS")
    }

    /// Only characters from space to tilde, without spaces at either end, cut to `maxLength`.
    static func clean(_ text: String, fallback: String) -> String {
        let ascii = text.unicodeScalars.filter { $0.isASCII && $0.value >= 0x20 && $0.value != 0x7F }
        let cleaned = String(String(String.UnicodeScalarView(ascii)).trimmingCharacters(in: .whitespaces).prefix(maxLength))
        return cleaned.isEmpty ? fallback : cleaned
    }
}
