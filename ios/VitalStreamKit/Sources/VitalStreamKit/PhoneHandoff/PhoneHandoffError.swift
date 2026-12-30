/// Why the old phone could not finish after a handoff.
public enum PhoneHandoffError: Error, Equatable, Sendable {
    /// The server unpaired this phone, but not all of its keys could be deleted. The next launch goes on with it.
    case keysNotDeleted
}
