import Foundation

/// The owner proves the key the phone is asked to approve is the client's: the client tool prints its key's eight words;
/// the phone asks for two of them, at places it picks at random, and compares them with the listed key's (case and spaces
/// ignored). A server that swaps the key or invents a credential is caught here, and only here.
public struct CredentialWordsCheck: Sendable {
    /// The places (1 to 8) whose words the owner types back, ascending.
    public let positions: [Int]
    private let credentialId: UUID
    private let publicKey: Data
    private let words: [String]

    /// Throws when the key's words cannot be made: then nothing can be approved.
    public init(for entry: CredentialForPhone) throws {
        let words = try entry.words()
        guard words.count == 8 else { throw CredentialReapprovalError.wordsDoNotMatch }
        var places = Array(1...8)
        places.shuffle()
        (self.words, credentialId, publicKey) = (words, entry.id, entry.publicKey)
        positions = Array(places.prefix(2)).sorted()
    }

    /// The confirmation approving needs; throws `wordsDoNotMatch` unless both words are the key's.
    public func confirm(_ typed: [Int: String]) throws -> ConfirmedWords {
        let normalize = { (text: String?) in (text ?? "").lowercased().filter { !$0.isWhitespace } }
        guard positions.allSatisfy({ normalize(typed[$0]) == words[$0 - 1] }) else {
            throw CredentialReapprovalError.wordsDoNotMatch
        }
        return ConfirmedWords(credentialId: credentialId, publicKey: publicKey)
    }
}
