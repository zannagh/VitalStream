/// Lets a caller that gave up on a request wait until its transport really ended, so that the next request never runs
/// next to it.
struct TransportEnd: Sendable {
    /// A cancelled transport ends at once; this only bounds one that does not.
    static let limit: Duration = .seconds(5)

    private let ended = OneReply<Void>()

    func reached() {
        ended.finish(.success(()))
    }

    /// Also waits when the caller is cancelled: a task of its own does the waiting.
    func wait() async {
        await Task { [ended] in
            await Deadline.atMost(Self.limit) { try? await ended.value() }
        }.value
    }
}
