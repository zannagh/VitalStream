import Foundation

/// Asks the server's public liveness route, `/alive`, whether it is up. (`/health` only answers on the internal port.)
public enum ServerHealth {
    /// True for a 2xx; false for any other status or no answer.
    public static func isHealthy(_ server: URL, session: URLSession = APISession.make()) async -> Bool {
        do {
            let (_, answer) = try await APIClient(baseURL: server, session: session).response("alive", method: "GET")
            return (200...299).contains(answer.statusCode)
        } catch {
            return false
        }
    }
}
