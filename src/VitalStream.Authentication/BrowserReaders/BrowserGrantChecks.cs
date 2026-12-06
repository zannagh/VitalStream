// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// What the server checks of a grant the phone sends (docs/web-reading.md): that the phone holds the request's secret,
/// that the grant verifies against the pinned identity key and answers that request for that browser key, and that the
/// newest manifest lists the grant, its key epoch and its group epochs. The wraps must cover exactly the grant's groups;
/// the server holds no key that opens them.
/// </summary>
internal static class BrowserGrantChecks
{
    /// <summary>A signed grant is far smaller; anything larger is refused before it is read.</summary>
    public const int MaxGrantBytes = 4096;

    /// <summary>Whether every field is present and of its size, and the wrap ids are distinct.</summary>
    public static bool HasValidShape(BrowserGrantUpload? upload) =>
        upload is { RequestId: var id, Secret.Length: BrowserReaderPolicy.SecretSize, Grant.Length: > 0 and <= MaxGrantBytes, Wraps: { Count: > 0 } wraps }
        && id != Guid.Empty
        && wraps.All(w => w is { Group: not null, Enc.Length: ReceiverWraps.EncapsulatedKeySize, Ciphertext.Length: ReceiverWraps.CiphertextSize }
            && w.WrapId != Guid.Empty)
        && wraps.Select(w => w.WrapId).Distinct().Count() == wraps.Count;

    /// <summary>Whether the secret the phone sent is the one whose hash the browser left with the request, and it is still open.</summary>
    public static bool AnswersRequest(BrowserReaderRequest? request, byte[] secret, DateTimeOffset now) =>
        request is not null && now < request.ExpiresAt
        && CryptographicOperations.FixedTimeEquals(SHA256.HashData(secret), request.SecretHash);

    /// <summary>The grant, verified and matched; or null with the reason it was refused.</summary>
    public static (BrowserGrant? Grant, string? Reason) Verify(Guid userId, byte[] signed, BrowserReaderRequest request, PhoneManifestPin pin, long nowMs)
    {
        BrowserGrant grant;
        try
        {
            grant = BrowserGrantVerifier.Verify(signed, userId, pin.IdentityPublicKey, nowMs);
        }
        catch (BrowserGrantException e)
        {
            return (null, Name(e.Refusal));
        }

        var hash = SHA256.HashData(signed);
        var reason = grant.RequestId != request.Id || !grant.ReceiverPublicKey.AsSpan().SequenceEqual(request.PublicKey) ? "other_request"
            : grant.KeyEpoch != pin.KeyEpoch ? "key_epoch"
            : !grant.Groups.All(g => pin.Listed.Any(l => l.Group == g.Group && l.GroupEpoch == g.GroupEpoch)) ? "group_epoch"
            : !pin.Grants.Any(g => g.GrantId == grant.GrantId && g.Hash.AsSpan().SequenceEqual(hash)) ? "not_listed"
            : null;
        return reason is null ? (grant, null) : (null, reason);
    }

    /// <summary>Whether there is exactly one wrap per group of the grant, at the grant's group epoch.</summary>
    public static bool WrapsMatch(BrowserGrant grant, IReadOnlyList<BrowserGrantWrapUpload> wraps) =>
        wraps.Count == grant.Groups.Count
        && grant.Groups.All(g => wraps.Count(w => w.Group == g.Group && w.GroupEpoch == g.GroupEpoch) == 1);

    /// <summary>The reason as the shared vector names it.</summary>
    public static string Name(BrowserGrantRefusal refusal) => refusal switch
    {
        BrowserGrantRefusal.Malformed => "malformed",
        BrowserGrantRefusal.UnknownVersion => "unknown_version",
        BrowserGrantRefusal.OtherAccount => "other_account",
        BrowserGrantRefusal.BadSignature => "bad_signature",
        BrowserGrantRefusal.BadLifetime => "bad_lifetime",
        BrowserGrantRefusal.ClockAhead => "clock_ahead",
        BrowserGrantRefusal.Expired => "expired",
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "Unknown refusal."),
    };
}
