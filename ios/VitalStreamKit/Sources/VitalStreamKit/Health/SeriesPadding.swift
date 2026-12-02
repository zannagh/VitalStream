import Foundation

enum SeriesPadding {
    /// Sets `payload.pad` so that its encoding is `size` bytes (the payload is left alone when it is already larger).
    static func fill(_ payload: inout SamplePayload, to size: Int) {
        payload.pad = ""
        guard let bare = try? payload.encoded().count, bare < size else {
            payload.pad = nil
            return
        }
        payload.pad = String(repeating: "0", count: size - bare)
    }
}
