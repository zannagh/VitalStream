import Foundation

/// Whether requests made with the device credential (sync, notices, write queue) may use an expensive or constrained
/// network (mobile data, a hotspot, Low Data Mode). The app sets it from "Upload over mobile data"; it is false while
/// that is Off. Applied to every such request, so the system refuses the connection itself, whatever code makes it.
public enum DeviceNetworkAccess {
    private static let lock = NSLock()
    nonisolated(unsafe) private static var allowed = true

    public static var allowsMobileData: Bool {
        get { lock.withLock { allowed } }
        set { lock.withLock { allowed = newValue } }
    }
}
