import Foundation

/// What one sync seals under and checks writes with: a manifest made from this phone's own confirmed one, and the phone's
/// own write grants.
struct SyncKeys {
    let manifest: KeyManifest
    let phoneGrants: PhoneWriteTrust?
}
