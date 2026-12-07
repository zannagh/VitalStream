import Foundation

/// The server's keys sealed to the phone's one-time key (HPKE `enc` and ciphertext).
struct PhoneMoveHandoffAnswer: Decodable {
    let enc: Data
    let ciphertext: Data
}
