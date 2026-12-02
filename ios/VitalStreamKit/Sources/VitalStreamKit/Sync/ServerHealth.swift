import Foundation

/// Whether the server can be reached at all: any answer counts, whatever its status. (Servers answer `/health` itself
/// only on their internal port, so the public one says 404.)
public enum ServerHealth {
    public static func isReachable(_ server: URL, session: URLSession = APISession.make()) async -> Bool {
        let client = APIClient(baseURL: server, session: session)
        return (try? await client.response("health", method: "GET")) != nil
    }
}
