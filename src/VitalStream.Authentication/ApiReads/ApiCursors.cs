// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Crypto;
using VitalStream.Crypto.Api;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Opaque paging cursors (see <see cref="CursorCipher"/>). A cursor is bound to the credential it was issued to and
/// to its query (feed, type and time range), so it cannot be replayed by another credential, for another account or
/// for another query, and its position cannot be read or moved. Queries still filter by account and readable groups
/// on their own; the cursor only says where to go on.
/// </summary>
public sealed class ApiCursors(InstanceKeys instance)
{
    private const string ChangesFeed = "changes";

    private const string SamplesFeed = "samples";

    /// <summary>A change position and when its client was last caught up (Unix seconds).</summary>
    public string SealChanges(Guid credentialId, long afterSeq, long caughtUpAt) =>
        CursorCipher.Seal(instance.Pepper, ChangesScope(credentialId), afterSeq, caughtUpAt);

    public bool TryOpenChanges(Guid credentialId, string text, out long afterSeq, out long caughtUpAt) =>
        CursorCipher.TryOpen(instance.Pepper, ChangesScope(credentialId), text, out afterSeq, out caughtUpAt);

    public string SealSamples(Guid credentialId, SampleRange range, long startUs, long changeSeq) =>
        CursorCipher.Seal(instance.Pepper, SamplesScope(credentialId, range), startUs, changeSeq);

    public bool TryOpenSamples(Guid credentialId, SampleRange range, string text, out long startUs, out long changeSeq) =>
        CursorCipher.TryOpen(instance.Pepper, SamplesScope(credentialId, range), text, out startUs, out changeSeq);

    public override string ToString() => nameof(ApiCursors);

    private static byte[] ChangesScope(Guid credentialId) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(ChangesFeed).Add(credentialId).ToArray();

    private static byte[] SamplesScope(Guid credentialId, SampleRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return new CanonicalWriter().Add(Vs1Suite.Name).Add(SamplesFeed).Add(credentialId)
            .Add(range.Type).Add(range.FromUs).Add(range.ToUs).ToArray();
    }
}
