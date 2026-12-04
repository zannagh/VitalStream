/// Why a request with the device credential could not be made.
public enum DeviceSessionError: Error, Equatable, Sendable {
    case notPaired
    /// The server no longer accepts any secret this phone holds: it has to be paired again.
    case unpaired
    /// 409: possibly another proposed secret is pending on the server, which means a copy of the current secret is in
    /// use, or the endpoint itself conflicts.
    case conflict
    /// The caller no longer wanted the request when its turn came: nothing was sent.
    case withdrawn
}
