import Foundation

/// The query part of a path the client was given. Foundation stops the process on a query that is not valid
/// percent-encoding, so one that is not (a space, a lone `%`) is encoded before it is used; a valid one is used as given.
enum QueryText {
    /// `query` ready to put in a URL.
    static func encoded(_ query: String) -> String? {
        isEncoded(query) ? query : query.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed)
    }

    /// True when every character may stand in a query and each `%` is followed by two hex digits.
    static func isEncoded(_ query: String) -> Bool {
        var pendingHexDigits = 0
        for scalar in query.unicodeScalars {
            if pendingHexDigits > 0 {
                guard scalar.properties.isASCIIHexDigit else {
                    return false
                }
                pendingHexDigits -= 1
            } else if scalar == "%" {
                pendingHexDigits = 2
            } else if !CharacterSet.urlQueryAllowed.contains(scalar) {
                return false
            }
        }
        return pendingHexDigits == 0
    }
}
