import Foundation

/// Argon2id parameters of a passphrase wrap. Unwrap refuses anything outside [floor, ceiling] before running Argon2id,
/// so someone who can write the database cannot weaken the passphrase KDF.
public struct KdfParameters: Equatable, Sendable {
    public static let argon2id = "argon2id"
    public static let hkdfSHA256 = "hkdf-sha256"
    public static let saltSize = 16
    public static let `default` = KdfParameters(memoryKiB: 128 * 1024, iterations: 3, parallelism: 1)
    public static let floor = KdfParameters(memoryKiB: 64 * 1024, iterations: 3, parallelism: 1)
    public static let ceiling = KdfParameters(memoryKiB: 256 * 1024, iterations: 6, parallelism: 1)

    public let memoryKiB: Int64
    public let iterations: Int64
    public let parallelism: Int64

    public init(memoryKiB: Int64, iterations: Int64, parallelism: Int64) {
        self.memoryKiB = memoryKiB
        self.iterations = iterations
        self.parallelism = parallelism
    }

    public func ensureAllowed() throws {
        guard (Self.floor.memoryKiB...Self.ceiling.memoryKiB).contains(memoryKiB),
              (Self.floor.iterations...Self.ceiling.iterations).contains(iterations),
              parallelism == 1
        else {
            throw VS1Error.kdfOutOfRange
        }
    }

    /// `canon("argon2id", memory_kib, iterations, parallelism)`, the `kdf` field of the wrap AAD.
    public func field() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(Self.argon2id)
            try writer.add(memoryKiB)
            try writer.add(iterations)
            try writer.add(parallelism)
        }
    }

    /// `canon("hkdf-sha256")`, the `kdf` field of recovery and credential wraps.
    public static func hkdfField() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(hkdfSHA256)
        }
    }
}
