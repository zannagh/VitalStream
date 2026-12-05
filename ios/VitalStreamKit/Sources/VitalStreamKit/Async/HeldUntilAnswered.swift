import Foundation

/// Asks an object something whose answer comes to a callback, and keeps the object alive until it came: a system
/// manager released early never answers.
@MainActor
public enum HeldUntilAnswered {
    public static func ask<Object: AnyObject>(_ object: Object, _ start: (Object, @escaping @Sendable () -> Void) -> Void) async {
        let reply = OneReply<Void>()
        start(object) { reply.finish(.success(())) }
        _ = try? await reply.value()
        // The last use: the object lives at least until the answer came.
        withExtendedLifetime(object) {}
    }
}
