import Foundation

/// Remembers, in a small local file, which steps are running. Steps still in the file at the next start never finished:
/// the app crashed or iOS ended it. The file holds step names only, and failing to write it never stops anything.
public final class CrashBreadcrumb: @unchecked Sendable {
    /// The steps the previous run left unfinished.
    public let unfinished: [CrashPhase]

    private let url: URL?
    private let lock = NSLock()
    private var active: [CrashPhase] = []

    /// Without a URL nothing is kept (tests).
    public init(url: URL?) {
        self.url = url
        let names = url.flatMap { try? Data(contentsOf: $0) }
            .flatMap { try? JSONDecoder().decode([String].self, from: $0) } ?? []
        unfinished = names.compactMap(CrashPhase.init(rawValue:))
        write()
    }

    /// `Application Support/VitalStream/breadcrumb.json`.
    public static func standard() -> CrashBreadcrumb {
        CrashBreadcrumb(url: URL.applicationSupportDirectory.appending(path: "VitalStream/breadcrumb.json"))
    }

    public func begin(_ phase: CrashPhase) {
        lock.withLock {
            active.append(phase)
            write()
        }
    }

    public func end(_ phase: CrashPhase) {
        lock.withLock {
            if let index = active.lastIndex(of: phase) {
                active.remove(at: index)
                write()
            }
        }
    }

    private func write() {
        guard let url, let data = try? JSONEncoder().encode(active.map(\.rawValue)) else {
            return
        }
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        var options: Data.WritingOptions = [.atomic]
        #if os(iOS)
        options.insert(.completeFileProtectionUntilFirstUserAuthentication)
        #endif
        try? data.write(to: url, options: options)
        var file = url
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? file.setResourceValues(values)
    }
}
