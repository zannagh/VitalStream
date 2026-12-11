import Foundation

/// An open demo: the synthetic data of `DemoData`, made once when the demo opens and held in memory only. It has no
/// credential store, network session, Health store, defaults or folder to reach for, so leaving it leaves nothing behind.
@MainActor
public final class DemoSession {
    /// A few background wakes, in a log that is never saved.
    public let wakes: WakeLog
    /// The diagnostics screen's rows, with made-up counts.
    public let types: [TypeDiagnostics]

    init(now: Date) {
        wakes = WakeLog(entries: DemoData.wakes(now: now))
        types = DemoData.types(now: now)
    }
}
