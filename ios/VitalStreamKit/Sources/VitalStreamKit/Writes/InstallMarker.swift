import Foundation

/// Tells a fresh install from an app start. The Keychain survives deleting the app, files and `UserDefaults` do not: a
/// marker in both means this install is the one that paired; a marker only in the Keychain means the app was deleted
/// and installed again, and the old pairing (with its device key) must not carry over without the write ledger.
public enum InstallMarker {
    /// Whether this start is the first of a reinstall: the Keychain has the marker, this install's flag is absent.
    /// Sets both afterwards. An unreadable Keychain (before first unlock) counts as "no": nothing is wiped or marked.
    public static func isReinstall(store: any CredentialStore, defaults: UserDefaults) -> Bool {
        let flag = "installMarker"
        guard !defaults.bool(forKey: flag) else {
            return false
        }
        let marked: Bool
        do {
            marked = try store.read(.installMarker) != nil
            try store.save(Data([1]), in: .installMarker)
        } catch {
            return false
        }
        defaults.set(true, forKey: flag)
        return marked
    }
}
