import Foundation

/// The sync state in one JSON file, readable after the first unlock and excluded from backups (anchors mean nothing on
/// another phone). A damaged file starts over, which is safe: the server refuses samples it already holds.
public struct FileSyncStateStore: SyncStateStore {
    private let url: URL

    public init(url: URL) {
        self.url = url
    }

    /// `Application Support/VitalStream/sync-state.json`.
    public static func standard() -> FileSyncStateStore {
        FileSyncStateStore(url: URL.applicationSupportDirectory.appending(path: "VitalStream/sync-state.json"))
    }

    public func load() throws -> SyncState? {
        let data: Data
        do {
            data = try Data(contentsOf: url)
        } catch CocoaError.fileReadNoSuchFile {
            return nil
        }
        return try? JSONDecoder().decode(SyncState.self, from: data)
    }

    public func delete() throws {
        do {
            try FileManager.default.removeItem(at: url)
        } catch CocoaError.fileNoSuchFile {
            // Nothing was saved.
        }
    }

    public func save(_ state: SyncState) throws {
        try FileManager.default.createDirectory(
            at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        var options: Data.WritingOptions = [.atomic]
        #if os(iOS)
        options.insert(.completeFileProtectionUntilFirstUserAuthentication)
        #endif
        try JSONEncoder().encode(state).write(to: url, options: options)
        var file = url
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try file.setResourceValues(values)
    }
}
