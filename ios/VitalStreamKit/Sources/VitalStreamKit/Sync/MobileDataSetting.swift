import Foundation

/// What may upload while the iPhone is on mobile data, a hotspot or in Low Data Mode. Set on this iPhone only.
public enum MobileDataSetting: String, CaseIterable, Sendable, Codable {
    /// Nothing uploads until the iPhone is on an unmetered network such as Wi-Fi.
    case off
    /// The recent window uploads; history waits for Wi-Fi or charging.
    case recentOnly
    /// Everything uploads, history too.
    case everything

    /// Recent only: it keeps the data fresh and costs little.
    public static let standard: MobileDataSetting = .recentOnly

    public var title: String {
        switch self {
        case .off: "Off"
        case .recentOnly: "Recent only"
        case .everything: "Everything"
        }
    }
}
