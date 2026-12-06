import Foundation

/// The name the departure `CLMonitor` is opened with, and Core Location's rule for such names. A name that breaks the
/// rule makes `CLMonitor.init` abort the app ("Monitor name is not valid"): only letters, digits and `_`, not starting
/// with `_`, at most 64 UTF-8 bytes. Apple's documentation states the stricter "only alphanumeric characters", which
/// this name keeps to.
public enum RegionMonitorName {
    /// The departure monitor's name. Never change it once shipped: iOS keeps the monitor's regions under this name.
    public static let departure = "VitalStreamDeparture"

    /// Whether Core Location accepts `name` for a monitor.
    public static func isValid(_ name: String) -> Bool {
        guard !name.isEmpty, name.utf8.count <= 64, !name.hasPrefix("_") else {
            return false
        }
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "_"))
        return name.unicodeScalars.allSatisfy(allowed.contains)
    }
}
