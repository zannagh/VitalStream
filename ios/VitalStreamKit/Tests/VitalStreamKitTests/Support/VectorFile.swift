import Foundation

/// Loads the shared JSON vectors straight from the repository's `test/vectors` (never copied), and other repository
/// files the tests compare against. Paths are found from this source file's location.
enum VectorFile {
    /// The repository root: this file is `ios/VitalStreamKit/Tests/VitalStreamKitTests/Support/VectorFile.swift`.
    static let repositoryRoot: URL = {
        var url = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 {
            url.deleteLastPathComponent()
        }
        return url
    }()

    /// The JSON object of `test/vectors/<relativePath>`.
    static func load(_ relativePath: String) throws -> JSON {
        let data = try Data(contentsOf: repositoryRoot.appending(path: "test/vectors/" + relativePath))
        return JSON(try JSONSerialization.jsonObject(with: data))
    }

    static func repositoryFile(_ relativePath: String) throws -> Data {
        try Data(contentsOf: repositoryRoot.appending(path: relativePath))
    }
}
