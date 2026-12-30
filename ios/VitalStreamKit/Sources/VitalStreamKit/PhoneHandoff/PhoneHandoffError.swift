/// Why the old phone could not finish after a handoff.
public enum PhoneHandoffError: Error, Equatable, Sendable {
    /// The server unpaired this phone, but not all of its keys could be deleted. The next launch goes on with it.
    case keysNotDeleted
    /// The server unpaired this phone and its keys are still here, and no launch deletes them: the handover was not noted, or
    /// the deletion failed and could not be noted.
    case keysKept
    /// The server took the handover, but this phone could not note it: it keeps its keys also after it is unpaired.
    case notNoted
}
