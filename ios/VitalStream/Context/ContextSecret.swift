import Foundation
import Security

/// The key that turns a Wi-Fi network into a stable id. Random, made on first use, held on this iPhone only (readable
/// after the first unlock, not backed up) and never sent anywhere, so no one can recompute an id from a network name.
enum ContextSecret {
    static func load() -> Data {
        let url = fileURL
        if let data = try? Data(contentsOf: url), data.count == 32 {
            return data
        }
        var bytes = [UInt8](repeating: 0, count: 32)
        let status = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        let data = status == errSecSuccess ? Data(bytes) : Data((0..<32).map { _ in UInt8.random(in: .min ... .max) })
        try? data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var excluded = url
        try? excluded.setResourceValues(values)
        return data
    }

    static func forget() {
        try? FileManager.default.removeItem(at: fileURL)
    }

    private static var fileURL: URL {
        let directory = (try? FileManager.default.url(
            for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true))
            ?? FileManager.default.temporaryDirectory
        return directory.appendingPathComponent("context-secret")
    }
}
