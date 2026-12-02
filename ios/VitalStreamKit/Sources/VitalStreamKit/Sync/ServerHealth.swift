import Foundation

/// Whether the server is up: its public liveness endpoint `/alive` answers with a 2xx. (`/health` is answered only on
/// the internal port.)
public enum ServerHealth {
    public static func isHealthy(_ server: URL, session: URLSession = APISession.make()) async -> Bool {
        let client = APIClient(baseURL: server, session: session)
        guard let (_, response) = try? await client.response("alive", method: "GET") else {
            return false
        }
        return (200..<300).contains(response.statusCode)
    }
}
