import Foundation

/// Reads a file that may not be readable yet (before the first unlock, say).
enum ProtectedFile {
    /// The file's bytes; empty when there is no file; nil when it exists but cannot be read now. Only a missing file
    /// counts as empty, so a log that cannot be read is never taken for an empty one and written over.
    static func contents(of url: URL) -> Data? {
        do {
            return try Data(contentsOf: url)
        } catch let error as CocoaError where error.code == .fileReadNoSuchFile {
            return Data()
        } catch {
            return nil
        }
    }
}
