/// What the sync calls after its uploads: one look at the write queue. The sync has just verified the manifest, so the
/// context carries the user id and the queue-signing key it vouched for.
public protocol WriteQueuePolling: Sendable {
    func poll(_ context: WriteContext) async
}
