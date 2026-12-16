import CryptoKit
import Foundation
@testable import VitalStreamKit

/// The phone manifest intake as the server runs it, for context groups: the seals of keys to add are held by group (a
/// new one replaces the group's earlier one), and a manifest upload whose new manifests list a context group (name, epoch
/// and key) the stored newest did not, without its held seal, is refused with 409 and nothing of it is stored. Manifests
/// stored earlier are skipped, so a resend after a lost reply goes through. The newest stored manifest is the head.
extension FakeMoveServer {
    func takeSeals(_ body: Data) throws -> Data {
        sealUploads.withLock { $0.append(body) }
        if let status = refuseNextSeals.withLock({ refuse in defer { refuse = nil }; return refuse }) {
            throw APIError.status(status)
        }
        let seals = try JSONDecoder().decode([String: [PhoneMoveSeal]].self, from: body)["seals"] ?? []
        heldSeals.withLock { held in
            for seal in seals {
                held[seal.target] = seal
            }
        }
        return Data()
    }

    func takeManifests(_ body: Data) throws -> Data {
        manifestUploads.withLock { $0.append(body) }
        if let status = refuseNextManifest.withLock({ refuse in defer { refuse = nil }; return refuse }) {
            throw APIError.status(status)
        }
        let manifests = try JSONDecoder().decode([String: [Data]].self, from: body)["manifests"] ?? []
        let fresh = storedManifests.withLock { stored in manifests.filter { !stored.contains($0) } }
        var listed = listedGroups.withLock { $0 } ?? []
        for signed in fresh {
            let manifest = try SignedPhoneManifest(parsing: signed).manifest
            guard manifest.groups.allSatisfy({ listed.contains($0) || sealHeld(for: $0) }) else {
                throw APIError.status(409)
            }
            listed = manifest.groups
        }
        if let newest = fresh.last {
            storedManifests.withLock { $0.append(contentsOf: fresh) }
            listedGroups.withLock { $0 = listed }
            head.withLock { $0 = Data(SHA256.hash(data: newest)) }
        }
        if loseNextManifestReply.withLock({ lose in defer { lose = false }; return lose }) {
            throw URLError(.networkConnectionLost)
        }
        return Data(#"{"counter":3,"hash":"AA=="}"#.utf8)
    }

    /// Drops the held seals, as a lost seal row would.
    func loseSeals() {
        heldSeals.withLock { $0 = [:] }
    }

    // Only context groups are added by a change 0; the others came with the move.
    private func sealHeld(for group: ManifestGroupKey) -> Bool {
        guard SyncEngine.contextGroups.contains(group.group) else {
            return true
        }
        let seal = heldSeals.withLock { $0[group.group] }
        return seal?.groupEpoch == group.groupEpoch && seal?.publicKey == group.publicKey
    }
}
