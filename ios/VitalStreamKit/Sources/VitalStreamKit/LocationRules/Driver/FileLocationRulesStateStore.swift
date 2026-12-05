import Foundation

/// The engine's state in one file, readable after the first unlock and not backed up: it holds the last fix.
public final class FileLocationRulesStateStore: LocationRulesStateStore {
    private let url: URL

    public init(url: URL) {
        self.url = url
    }

    public static func standard() -> FileLocationRulesStateStore {
        let directory = (try? FileManager.default.url(
            for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)) ?? FileManager.default.temporaryDirectory
        return FileLocationRulesStateStore(url: directory.appendingPathComponent("location-rules.json"))
    }

    /// Nil when there is none or it cannot be read: the engine then starts afresh.
    public func load() -> LocationRulesState? {
        (try? Data(contentsOf: url)).flatMap { try? JSONDecoder().decode(LocationRulesState.self, from: $0) }
    }

    public func save(_ state: LocationRulesState) {
        guard let data = try? JSONEncoder().encode(state),
              (try? data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])) != nil else {
            return
        }
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var excluded = url
        try? excluded.setResourceValues(values)
    }

    public func erase() {
        try? FileManager.default.removeItem(at: url)
    }
}
