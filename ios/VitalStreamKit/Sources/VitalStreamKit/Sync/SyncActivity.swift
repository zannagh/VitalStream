import Foundation

/// What the running sync is doing and whether it gets anywhere. The watchdog reads it; a stuck sync stops noting.
public final class SyncActivity: @unchecked Sendable {
    private let lock = NSLock()
    private var steps = 0
    private var current: CrashPhase?
    private var observer: (@Sendable (CrashPhase?) -> Void)?

    public init() {}

    /// Goes up with every read and upload attempt that starts or ends.
    public var progress: Int {
        lock.withLock { steps }
    }

    public var phase: CrashPhase? {
        lock.withLock { current }
    }

    public func step() {
        lock.withLock { steps += 1 }
    }

    func enter(_ phase: CrashPhase?) {
        let notify = lock.withLock {
            steps += 1
            current = phase
            return observer
        }
        notify?(phase)
    }

    func observe(_ body: @escaping @Sendable (CrashPhase?) -> Void) {
        lock.withLock { observer = body }
    }
}
