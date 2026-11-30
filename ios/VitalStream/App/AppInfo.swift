import Foundation

/// Version and build from the bundle, for the about line.
enum AppInfo {
    static var version: String {
        value(for: "CFBundleShortVersionString")
    }

    static var build: String {
        value(for: "CFBundleVersion")
    }

    private static func value(for key: String) -> String {
        Bundle.main.object(forInfoDictionaryKey: key) as? String ?? "?"
    }
}
