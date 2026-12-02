/// How far the sync has read a type.
public enum AnchorProgress: String, Sendable {
    /// Nothing read and acknowledged yet.
    case none = "None"
    /// Read in part: more pages wait, or the last run stopped before the end.
    case partial = "Partial"
    /// The recent window and the history both came back empty in this app run.
    case caughtUp = "Caught up"
    /// Anchors are saved, but no run since the app started read this type to the end.
    case saved = "Saved, not checked since the app started"
}
