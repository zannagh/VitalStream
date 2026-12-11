// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Web.Tests.Devices;

/// <summary>A made-up phone that signs manifests and browser grants for one account: one identity key, one phone, three groups.</summary>
internal sealed class SyntheticPhoneChain : IDisposable
{
    private readonly Key identity = SigningKeys.Create();

    private readonly Guid userId;

    private readonly ManifestPhone phone;

    private readonly List<ManifestGroupKey> groups;

    public SyntheticPhoneChain(Guid userId, Guid? phoneId = null)
    {
        this.userId = userId;
        using var upload = SigningKeys.Create();
        phone = new ManifestPhone(phoneId ?? Guid.NewGuid(), X25519PublicKey(), SigningKeys.PublicKeyBytes(upload));
        groups = [.. new[] { "activity", "sleep", "vitals" }.Select(g => new ManifestGroupKey(g, 1, X25519PublicKey()))];
    }

    /// <summary>Gets the public half of the identity key that signs the manifests.</summary>
    public byte[] IdentityPublicKey => SigningKeys.PublicKeyBytes(identity);

    /// <summary>Gets the groups the manifests list, all at group epoch 1.</summary>
    public IReadOnlyList<ManifestGroupKey> Groups => groups;

    /// <summary>The account's first manifest, signed at <paramref name="atMs"/>.</summary>
    public byte[] Genesis(long atMs) => Sign(1, atMs, [], KeyChange.Genesis);

    /// <summary>The manifest after <paramref name="previous"/>, with the same keys.</summary>
    public byte[] Next(byte[] previous, long counter, long atMs) => Sign(counter, atMs, SHA256.HashData(previous), KeyChange.None);

    /// <summary>The manifest after <paramref name="previous"/>, with the same keys, listing <paramref name="grants"/> (signed grants).</summary>
    public byte[] Next(byte[] previous, long counter, long atMs, params byte[][] grants) => Sign(
        counter,
        atMs,
        SHA256.HashData(previous),
        KeyChange.None,
        [.. grants.Select(g => new ManifestGrant(BrowserGrantVerifier.Verify(g, userId, SigningKeys.PublicKeyBytes(identity), atMs).GrantId, SHA256.HashData(g)))
            .OrderBy(g => g.GrantId.ToString("N"), StringComparer.Ordinal)]);

    /// <summary>A grant signed by this phone's identity key.</summary>
    public byte[] SignGrant(BrowserGrant grant) => BrowserGrantSigner.Sign(grant, identity);

    /// <summary>The time correction after <paramref name="previous"/>: the same content, signed at <paramref name="atMs"/>.</summary>
    public byte[] Correction(byte[] previous, long counter, long atMs) =>
        Sign(counter, atMs, SHA256.HashData(previous), KeyChange.TimeCorrection);

    /// <summary>Genesis, then each next one a second later: <paramref name="count"/> manifests in all.</summary>
    public List<byte[]> Run(int count, long startMs)
    {
        var run = new List<byte[]> { Genesis(startMs) };
        for (var counter = 2; counter <= count; counter++)
        {
            run.Add(Next(run[^1], counter, startMs + ((counter - 1) * 1000)));
        }

        return run;
    }

    public void Dispose() => identity.Dispose();

    private static byte[] X25519PublicKey()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }

    private byte[] Sign(long counter, long atMs, byte[] previousHash, KeyChange change, List<ManifestGrant>? grants = null) => PhoneManifestSigner.Sign(
        new PhoneManifest(
            userId,
            1,
            counter,
            atMs,
            previousHash,
            change,
            SigningKeys.PublicKeyBytes(identity),
            [],
            [],
            phone.PhoneId,
            [phone],
            groups,
            grants ?? []),
        identity);
}
