import Foundation

/// The events recorded since the log's last full write, one JSON line each, appended so a point costs one short write
/// instead of rewriting the whole log. Readable after the first unlock and not backed up, like the log. A line cut short
/// by a crash is skipped; every line starts on a new line, so the next one is not spoiled.
struct ContextJournal {
    let url: URL

    func append(_ event: ContextEvent) {
        guard var line = try? JSONEncoder().encode(event) else {
            return
        }
        line.insert(UInt8(ascii: "\n"), at: 0)
        if !FileManager.default.fileExists(atPath: url.path) {
            FileManager.default.createFile(
                atPath: url.path, contents: nil,
                attributes: [.protectionKey: FileProtectionType.completeUntilFirstUserAuthentication])
            var values = URLResourceValues()
            values.isExcludedFromBackup = true
            var excluded = url
            try? excluded.setResourceValues(values)
        }
        guard let handle = try? FileHandle(forWritingTo: url) else {
            return
        }
        defer { try? handle.close() }
        _ = try? handle.seekToEnd()
        try? handle.write(contentsOf: line)
    }

    /// The events in the order they were written; unreadable lines are left out. Nil when the file cannot be read now.
    func read() -> [ContextEvent]? {
        guard let data = ProtectedFile.contents(of: url) else {
            return nil
        }
        let decoder = JSONDecoder()
        return data.split(separator: UInt8(ascii: "\n")).compactMap { try? decoder.decode(ContextEvent.self, from: Data($0)) }
    }

    func clear() {
        try? FileManager.default.removeItem(at: url)
    }
}
