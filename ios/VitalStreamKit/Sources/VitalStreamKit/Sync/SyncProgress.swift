/// How the steps of a run say that it gets somewhere. Each run sets its own `report`, which does nothing once a newer
/// run began (`RunLease`); outside a run it does nothing.
enum SyncProgress {
    @TaskLocal static var report: @Sendable () -> Void = {}
}
