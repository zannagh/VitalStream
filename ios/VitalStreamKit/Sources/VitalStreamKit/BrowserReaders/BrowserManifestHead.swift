import Foundation

/// Reconciles a head that advanced while an approval was open. Accepts only a verified continuation of this phone's pin.
struct BrowserManifestHead {
    let device: any DeviceRequesting
    let userId: UUID

    private struct Chain: Decodable {
        let manifests: [Data]
        let headCounter: Int64
    }

    func newest(_ slots: any PhoneManifestSlots, now: Date, confirm: Bool) async throws -> PhoneManifestPin {
        let base = try slots.update(userId) { slot in
            guard case .confirmed(let pin) = slot.base else { throw BrowserApprovalFlowError.noKeys }
            return pin
        }
        let headBytes = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        let head = try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: headBytes)
        if head.counter == base.counter, head.hash == base.manifestHash {
            return base
        }
        guard head.counter > base.counter else { throw DeviceSessionError.conflict }
        let path = "sync/v1/phone-manifest/chain?after=\(base.counter)"
        let bytes = try await device.send(path, method: "GET", body: nil)
        let chain = try JSONDecoder().decode(Chain.self, from: bytes)
        let pin = try PhoneManifestSlotRules.nextPin(chain.manifests, userId, after: .confirmed(base), now: now)
        guard pin.counter == head.counter, pin.counter == chain.headCounter, pin.manifestHash == head.hash,
              pin.keyEpoch == base.keyEpoch, pin.phone == base.phone, pin.identityKey == base.identityKey else {
            throw DeviceSessionError.conflict
        }
        if confirm {
            try record(chain.manifests, base: base, pin: pin, slots: slots)
        }
        return pin
    }

    private func record(_ manifests: [Data], base: PhoneManifestPin, pin: PhoneManifestPin, slots: any PhoneManifestSlots) throws {
        try slots.update(userId) { slot in
            if slot.base == .confirmed(pin) { return }
            guard slot.base == .confirmed(base) else { throw DeviceSessionError.conflict }
            let common = zip(slot.unconfirmed, manifests).prefix { $0.0 == $0.1 }.count
            if common == manifests.count {
                slot.unconfirmed.removeFirst(common)
            } else {
                // Preserve pending changes of keys for their own settlement path.
                guard try slot.unconfirmed.allSatisfy({ try SignedPhoneManifest(parsing: $0).manifest.keyEpoch == base.keyEpoch }) else {
                    throw DeviceSessionError.conflict
                }
                slot.unconfirmed.removeAll()
            }
            slot.base = .confirmed(pin)
            slot.sent = Array((slot.sent + manifests).suffix(PhoneManifestSlot.keptSent))
        }
    }
}
