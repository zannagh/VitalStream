/// What stops when this iPhone is unpaired: the foreground timer, a running sync, the scheduled background runs and
/// (through `stopHealth`) the Health observers and background delivery.
@MainActor
public struct SyncShutdown {
    private let coordinator: SyncCoordinator
    private let background: BackgroundSync
    private let stopHealth: @MainActor () async -> Void

    public init(
        coordinator: SyncCoordinator,
        background: BackgroundSync,
        stopHealth: @escaping @MainActor () async -> Void
    ) {
        self.coordinator = coordinator
        self.background = background
        self.stopHealth = stopHealth
    }

    public func run() async {
        coordinator.stopForeground()
        background.cancelAll()
        await stopHealth()
    }
}
