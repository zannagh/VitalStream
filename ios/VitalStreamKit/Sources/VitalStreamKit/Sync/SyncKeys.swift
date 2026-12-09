import Foundation

/// What one sync seals under and checks writes with: the account's manifest (the server's, or one made from this phone's
/// own when it holds the keys) and, under phone keys, the phone's own write grants.
struct SyncKeys {
    let manifest: KeyManifest
    let phoneGrants: PhoneWriteTrust?
}
