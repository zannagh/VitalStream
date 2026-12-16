import CryptoKit
import Foundation
@testable import VitalStreamKit

/// The server's two-phase rotation rules (`DeviceAuthenticator`), enough of them to test the phone against.
final class RotatingServer: Sendable {
    struct State {
        var current: Data
        var pending: Data?
        var retired: Data?
        var revoked = false
        /// Answers of the next requests are lost: the server acts, the phone gets a 500.
        var loseAnswers = 0
        /// The next requests never arrive.
        var dropRequests = 0
        var retiredUses = 0
        /// Unknown secrets are over the failure limit: 429 with `WWW-Authenticate`.
        var limitRefusals = false
        /// Accepted requests get a 429 afterwards, as the request limit and the upload budget do.
        var limitAccepted = false
        /// Accepted requests are refused by the endpoint itself: 409 with this body.
        var endpointRefusal: Data?
        var presented: [Data] = []
        var proposals: [Data] = []
    }

    let state: Locked<State>

    init(secret: Data) {
        state = Locked(State(current: Data(SHA256.hash(data: secret))))
    }

    func answer(_ request: URLRequest) -> (Int, [String: String], Data) {
        state.withLock { state in
            if state.dropRequests > 0 {
                state.dropRequests -= 1
                return (500, [:], Data())
            }
            let status = Self.step(&state, request)
            if state.loseAnswers > 0 {
                state.loseAnswers -= 1
                return (500, [:], Data())
            }
            if status == 401 {
                let headers = ["WWW-Authenticate": "Bearer"]
                return (state.limitRefusals ? 429 : 401, headers, Data())
            }
            if status == 204, let refusal = state.endpointRefusal {
                return (409, [:], refusal)
            }
            return (state.limitAccepted && status == 204 ? 429 : status, [:], Data())
        }
    }

    private static func step(_ state: inout State, _ request: URLRequest) -> Int {
        let bearer = request.value(forHTTPHeaderField: "Authorization") ?? ""
        guard !state.revoked, let secret = bearer.split(separator: "_", maxSplits: 2).last.map(String.init),
              let bytes = Base64URL.decode(secret)
        else {
            return 401
        }
        let hash = Data(SHA256.hash(data: bytes))
        state.presented.append(hash)
        let next = request.value(forHTTPHeaderField: DeviceSession.nextSecretHeader).flatMap(Base64URL.decode)
        if hash == state.pending {
            (state.retired, state.current, state.pending) = (state.current, hash, nil)
            return 204
        }
        if hash == state.current {
            guard let next else {
                return 204
            }
            state.proposals.append(next)
            if let pending = state.pending, pending != next {
                return 409
            }
            state.pending = next
            return 204
        }
        if hash == state.retired {
            state.retiredUses += 1
        }
        return 401
    }
}
