import Foundation

enum ServerJSON {
    /// A decoder for the server's answers, which write ISO 8601 times with or without fractions of a second.
    static func decoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let text = try decoder.singleValueContainer().decode(String.self)
            let plain = Date.ISO8601FormatStyle()
            let fractions = Date.ISO8601FormatStyle(includingFractionalSeconds: true)
            if let date = (try? fractions.parse(text)) ?? (try? plain.parse(text)) {
                return date
            }
            throw DecodingError.dataCorrupted(.init(codingPath: [], debugDescription: "Not a date"))
        }
        return decoder
    }
}
