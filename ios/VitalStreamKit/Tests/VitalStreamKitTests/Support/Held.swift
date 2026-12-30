/// Holds a fake server's answer until the test lets it go, so the order of two steps never depends on how fast the machine is.
final class Held: Sendable {
    private let arrived = AsyncStream.makeStream(of: Void.self)
    private let released = AsyncStream.makeStream(of: Void.self)

    /// The fake's side: says that it was asked, then waits for `release`. After that it holds nobody.
    func hold() async {
        arrived.continuation.finish()
        for await _ in released.stream {}
    }

    func waitUntilAsked() async {
        for await _ in arrived.stream {}
    }

    func release() {
        released.continuation.finish()
    }
}
