import Foundation

/// How many manifests in a row might be future-dated, so how many one correction would have to repair.
///
/// With a server time there is a second clock: the count is measured from the manifests' times alone, against the earlier
/// of the two clocks, and remembered. Without one, every manifest signed since that measurement counts as future on top.
struct FutureRunCount: Equatable, Sendable {
    /// The run as last measured with a server time, the manifest signed then included.
    var measured = 0
    /// Manifests signed since, without a server time.
    var unmeasured = 0

    /// The count with one more manifest at `atMs`, and the state to keep if it is signed. `recentMs` are the times of the
    /// manifests before it, oldest first.
    func adding(atMs: Int64, recentMs: ArraySlice<Int64>, nowMs: Int64, serverMs: Int64?) -> (count: Int, next: FutureRunCount) {
        guard let serverMs else {
            let count = measured + unmeasured + 1
            return (count, FutureRunCount(measured: measured, unmeasured: unmeasured + 1))
        }
        let reference = min(nowMs, serverMs)
        guard atMs - reference > PhoneManifestCorrections.leadMs else {
            return (0, FutureRunCount())
        }
        let count = 1 + recentMs.reversed().prefix { $0 - reference > PhoneManifestCorrections.leadMs }.count
        return (count, FutureRunCount(measured: count, unmeasured: 0))
    }
}
