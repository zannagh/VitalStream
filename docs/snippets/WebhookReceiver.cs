#nullable enable

// Needs the package NSec.Cryptography.
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSec.Cryptography;

public sealed class WebhookReceiver
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    private readonly Guid credential;
    private readonly byte[] secret;
    private readonly string privateKey;

    // The secret checks who sent a message; the private key opens it.
    public WebhookReceiver(string secretText, string privateKeyText)
    {
        if (!secretText.StartsWith("vsw_", StringComparison.Ordinal) || secretText.Length != 80)
        {
            throw new ArgumentException("Not a webhook secret.", nameof(secretText));
        }

        credential = Guid.ParseExact(secretText.AsSpan(4, 32), "N");
        secret = Base64Url.DecodeFromChars(secretText.AsSpan(37));
        privateKey = privateKeyText;
    }

    // A new private key to keep, and the public key to paste into VitalStream.
    public static (string PrivateKey, string PublicKey) NewKeyPair()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
        return (Convert.ToBase64String(key.Export(KeyBlobFormat.RawPrivateKey)), Convert.ToBase64String(key.PublicKey.Export(KeyBlobFormat.RawPublicKey)));
    }

    // The eight words of the public key of your own private key (base64), as the phone shows them before approving this key
    // after the account's keys moved to it; you type them back there. The word list is the EFF large wordlist; its dice
    // numbers are skipped.
    public static IReadOnlyList<string> Words(string privateKey, string wordList)
    {
        var listed = wordList.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => !w.All(char.IsAsciiDigit)).ToArray();
        using var key = Key.Import(KeyAgreementAlgorithm.X25519, Convert.FromBase64String(privateKey.Trim()), KeyBlobFormat.RawPrivateKey);
        var publicKey = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var fingerprint = SHA256.HashData(Canon("VS1", "fingerprint", "api-receiver", publicKey));
        return [.. Enumerable.Range(0, 8).Select(i => listed[(int)(BinaryPrimitives.ReadUInt32BigEndian(fingerprint.AsSpan(4 * i)) % 7776)])];
    }

    // Throws unless the signature is right and the message is fresh. Check it before parsing the body.
    public void Verify(string delivery, string timestamp, string signature, byte[] body, DateTimeOffset now)
    {
        var key = Hkdf(secret, Canon("VS1", "webhook-sign", credential));
        byte[] signed = [.. Encoding.ASCII.GetBytes($"{delivery}.{timestamp}."), .. body];
        var expected = "v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(key, signed));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature)))
        {
            throw new CryptographicException("Wrong signature.");
        }

        if ((now - DateTimeOffset.FromUnixTimeSeconds(long.Parse(timestamp))).Duration() > MaxAge)
        {
            throw new CryptographicException("Too old.");
        }
    }

    // The payload is null for a deleted or damaged record.
    public List<(JsonElement Record, byte[]? Payload)> Open(JsonElement message) => Open(message, privateKey);

    // The same for an answer of the API, which comes over TLS and has no signature.
    public static List<(JsonElement Record, byte[]? Payload)> Open(JsonElement message, string privateKeyText)
    {
        var key = Convert.FromBase64String(privateKeyText.Trim());
        var keys = message.GetProperty("keys");
        var user = keys.GetProperty("userId").GetGuid();
        var groups = OpenGroups(keys, user, key);
        var dataKeys = keys.GetProperty("dataKeys").EnumerateArray()
            .ToDictionary(k => k.GetProperty("id").GetGuid(), k => OpenDataKey(k, user, groups));
        return [.. message.GetProperty("records").EnumerateArray().Select(r => (r, OpenRecord(r, user, dataKeys)))];
    }

    private static byte[]? OpenRecord(JsonElement r, Guid user, Dictionary<Guid, (byte[] Key, byte[] Tag, string Group)> dataKeys)
    {
        if (r.GetProperty("change").GetString() == "deleted" || !r.TryGetProperty("ciphertext", out var ciphertext))
        {
            return null;
        }

        var (key, tag, group) = dataKeys[r.GetProperty("dataKeyId").GetGuid()];
        var aad = Canon(
            "VS1", "sample", user, group, r.GetProperty("uuid").GetGuid(), Text(r, "type"), Number(r, "startUs"), Number(r, "endUs"),
            r.GetProperty("sourceId").GetGuid(), Number(r, "payloadVersion"), tag);
        var padded = Decrypt(AeadAlgorithm.ChaCha20Poly1305, key, Bytes(r, "nonce"), ciphertext.GetBytesFromBase64(), aad);
        return padded[..Array.LastIndexOf(padded, (byte)0x80)];
    }

    private static (byte[] Key, byte[] Tag, string Group) OpenDataKey(JsonElement k, Guid user, Dictionary<(string Group, long Epoch), byte[]> groups)
    {
        var (group, epoch) = (Text(k, "group"), Number(k, "groupEpoch"));
        var key = HpkeOpen(groups[(group, epoch)], Bytes(k, "enc"), Canon("VS1", "dek", user, group, epoch), Bytes(k, "wrapped"));
        var tag = Bytes(k, "commitTag");
        var commit = Canon("VS1", "commit");
        return CryptographicOperations.FixedTimeEquals(tag, HMACSHA256.HashData(Hkdf(key, commit), commit))
            ? (key, tag, group)
            : throw new CryptographicException("Wrong data key.");
    }

    // RFC 9180, base mode: X25519, HKDF-SHA256, ChaCha20-Poly1305.
    private static byte[] HpkeOpen(byte[] privateKey, byte[] enc, byte[] info, byte[] ciphertext)
    {
        byte[] kem = [.. "KEM"u8, 0, 0x20];
        byte[] suite = [.. "HPKE"u8, 0, 0x20, 0, 1, 0, 3];
        using var key = Key.Import(KeyAgreementAlgorithm.X25519, privateKey, KeyBlobFormat.RawPrivateKey);
        var peer = PublicKey.Import(KeyAgreementAlgorithm.X25519, enc, KeyBlobFormat.RawPublicKey);
        var parameters = new SharedSecretCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        using var agreed = KeyAgreementAlgorithm.X25519.Agree(key, peer, in parameters)!;
        var eae = Extract(kem, [], "eae_prk", agreed.Export(SharedSecretBlobFormat.RawSharedSecret));
        var shared = Expand(kem, eae, "shared_secret", [.. enc, .. key.PublicKey.Export(KeyBlobFormat.RawPublicKey)], 32);
        byte[] context = [0, .. Extract(suite, [], "psk_id_hash", []), .. Extract(suite, [], "info_hash", info)];
        var secret = Extract(suite, shared, "secret", []);
        return Decrypt(
            AeadAlgorithm.ChaCha20Poly1305, Expand(suite, secret, "key", context, 32), Expand(suite, secret, "base_nonce", context, 12), ciphertext, []);
    }

    private static byte[] Extract(byte[] suite, byte[] salt, string label, byte[] ikm) =>
        HKDF.Extract(HashAlgorithmName.SHA256, [.. "HPKE-v1"u8, .. suite, .. Encoding.ASCII.GetBytes(label), .. ikm], salt);

    private static byte[] Expand(byte[] suite, byte[] prk, string label, byte[] info, int length) =>
        HKDF.Expand(HashAlgorithmName.SHA256, prk, length, [0, (byte)length, .. "HPKE-v1"u8, .. suite, .. Encoding.ASCII.GetBytes(label), .. info]);

    private static byte[] Hkdf(byte[] key, byte[] info) => HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, [], info);

    private static byte[] Decrypt(AeadAlgorithm algorithm, byte[] key, byte[] nonce, byte[] ciphertext, byte[] aad)
    {
        using var imported = Key.Import(algorithm, key, KeyBlobFormat.RawSymmetricKey);
        return algorithm.Decrypt(imported, nonce, aad, ciphertext) ?? throw new CryptographicException("Decryption failed.");
    }

    // Each field with a 2-byte length; ids as 16 bytes, numbers as 8 bytes, text as UTF-8.
    private static byte[] Canon(params object[] fields)
    {
        using var output = new MemoryStream();
        foreach (var field in fields)
        {
            var bytes = field switch
            {
                Guid id => id.ToByteArray(bigEndian: true),
                long number => BigEndian(number),
                string text => Encoding.UTF8.GetBytes(text),
                _ => (byte[])field,
            };
            output.Write([(byte)(bytes.Length >> 8), (byte)bytes.Length]);
            output.Write(bytes);
        }

        return output.ToArray();
    }

    private static byte[] BigEndian(long value)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static long Number(JsonElement element, string name) => element.GetProperty(name).GetInt64();

    private static byte[] Bytes(JsonElement element, string name) => element.GetProperty(name).GetBytesFromBase64();

    private static Dictionary<(string Group, long Epoch), byte[]> OpenGroups(JsonElement keys, Guid user, byte[] privateKey)
    {
        var (receiver, epoch) = (keys.GetProperty("credentialId").GetGuid(), Number(keys, "keyEpoch"));
        return keys.GetProperty("groups").EnumerateArray().ToDictionary(
            g => (Text(g, "group"), Number(g, "groupEpoch")),
            g => HpkeOpen(
                privateKey,
                Bytes(g, "enc"),
                Canon("VS1", "receiver-wrap", user, g.GetProperty("wrapId").GetGuid(), receiver, epoch, Text(g, "group"), Number(g, "groupEpoch")),
                Bytes(g, "ciphertext")));
    }
}
