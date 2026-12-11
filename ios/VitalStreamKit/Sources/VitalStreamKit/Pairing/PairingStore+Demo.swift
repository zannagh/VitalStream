import Foundation

extension PairingStore {
    /// Opens the demo, from the first screen only: synthetic data in memory (`DemoSession`), nothing stored and nothing
    /// sent. While it is open no code is taken (`scanned`), so no real pairing starts.
    public func enterDemo() {
        guard state == .enterServer, demo == nil else {
            return
        }
        demo = DemoSession(now: now())
    }

    /// Back to the first screen; the demo's data goes with it.
    public func leaveDemo() {
        demo = nil
    }
}
