import Foundation

/// Remembers, in a small local file, which steps are running. Steps still in the file at the next start never finished:
/// the app crashed or iOS ended it. The file holds step names only, and failing to write it never stops anything.
public final class CrashBreadcrumb: @unchecked Sendable {
    /// The steps the previous run left unfinished.
    public let unfinished: [CrashPhase]

    private let url: URL?
    private let lock = NSLock()
    private var active: [(phase: CrashPhase, run: UUID?)] = []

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

    /// `run` names the sync run the step belongs to; runs of which one was given up on end only their own steps.
    public func begin(_ phase: CrashPhase, run: UUID? = nil) {
        lock.withLock {
            active.append((phase, run))
            write()
        }
    }

    public func end(_ phase: CrashPhase, run: UUID? = nil) {
        lock.withLock {
            if let index = active.lastIndex(where: { $0.phase == phase && $0.run == run }) {
                active.remove(at: index)
                write()
            }
        }
    }

    /// Takes back the steps of every sync run: an earlier one that was given up on is not a crash.
    func endRuns() {
        lock.withLock {
            guard active.contains(where: { $0.run != nil }) else {
                return
            }
            active.removeAll { $0.run != nil }
            write()
        }
    }

    private func write() {
        guard let url, let data = try? JSONEncoder().encode(active.map(\.phase.rawValue)) else {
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
