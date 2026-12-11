import Foundation

/// Version, build and default server from the bundle.
enum AppInfo {
    static var version: String {
        value(for: "CFBundleShortVersionString")
    }

    static var build: String {
        value(for: "CFBundleVersion")
    }

    /// The build's default server (`VS_DEFAULT_SERVER` in `VitalStream.xcconfig`); empty means the kit's default.
    static var defaultServer: String {
        value(for: "VSDefaultServer")
    }

    private static func value(for key: String) -> String {
        Bundle.main.object(forInfoDictionaryKey: key) as? String ?? "?"
    }
}
