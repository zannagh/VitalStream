import Foundation

/// Where this phone keeps its phone keys, for the steps the pairing store takes on its own.
public struct PhoneKeysPlace {
    let folder: URL
    let slots: @MainActor () throws -> FilePhoneManifestSlots

    public init(folder: URL, protectedDataAvailable: @escaping @MainActor () -> Bool) {
        self.init(folder: folder) {
            try FilePhoneManifestSlots.onThisPhone(folder: folder, protectedDataAvailable: protectedDataAvailable())
        }
    }

    init(folder: URL, slots: @escaping @MainActor () throws -> FilePhoneManifestSlots) {
        self.folder = folder
        self.slots = slots
    }
}
