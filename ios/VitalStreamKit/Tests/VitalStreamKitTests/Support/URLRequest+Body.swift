import Foundation

extension URLRequest {
    /// The body, which URLSession hands to a protocol as a stream.
    var sentBody: Data {
        if let httpBody {
            return httpBody
        }
        guard let stream = httpBodyStream else {
            return Data()
        }
        stream.open()
        defer {
            stream.close()
        }
        var data = Data()
        var buffer = [UInt8](repeating: 0, count: 4096)
        while stream.hasBytesAvailable {
            let count = stream.read(&buffer, maxLength: buffer.count)
            if count <= 0 {
                break
            }
            data.append(contentsOf: buffer[0..<count])
        }
        return data
    }

    var sentJSON: [String: Any] {
        (try? JSONSerialization.jsonObject(with: sentBody)) as? [String: Any] ?? [:]
    }
}
