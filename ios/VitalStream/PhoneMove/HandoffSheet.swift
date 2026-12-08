import Foundation
import VitalStreamKit

/// A scanned new iPhone's code, as the sheet that compares and hands over shows it.
struct HandoffSheet: Identifiable {
    let offer: PhoneHandoffOffer

    var id: UUID {
        offer.deviceId
    }
}
