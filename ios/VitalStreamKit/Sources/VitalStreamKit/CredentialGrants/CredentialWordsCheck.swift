import Foundation

/// The owner proves the key the phone is asked to approve is the client's: the client tool prints its key's eight words,
/// and the owner types all eight back on the phone, in order (case, spaces and commas ignored). A server that swaps the key
/// or invents a credential is caught here, and only here; with all eight words it would have to find a key whose 128-bit
/// fingerprint prefix matches.
public struct CredentialWordsCheck: Sendable {
    private let credentialId: UUID
    private let publicKey: Data
    private let words: [String]

    /// Throws when the key's words cannot be made: then nothing can be approved.
    public init(for entry: CredentialForPhone) throws {
        let words = try entry.words()
        guard words.count == 8 else { throw CredentialReapprovalError.wordsDoNotMatch }
        (self.words, credentialId, publicKey) = (words, entry.id, entry.publicKey)
    }

    /// The confirmation approving needs; throws `wordsDoNotMatch` unless the text holds exactly the key's eight words.
    public func confirm(_ typed: String) throws -> ConfirmedWords {
        let given = typed.lowercased().split { $0.isWhitespace || $0 == "," }.map(String.init)
        guard given == words else {
            throw CredentialReapprovalError.wordsDoNotMatch
        }
        return ConfirmedWords(credentialId: credentialId, publicKey: publicKey)
    }
}
