import Foundation

/// `GET /health`, which answers anyone: whether the server can be reached at all.
public enum ServerHealth {
    public static func isReachable(_ server: URL, session: URLSession = APISession.make()) async -> Bool {
        let client = APIClient(baseURL: server, session: session)
        return (try? await client.send("health", method: "GET")) != nil
    }
}
