// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Crypto;
using VitalStream.Crypto.Api;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Opaque paging cursors (see <see cref="CursorCipher"/>). A cursor is bound to the reader (credential or browser grant) it was issued to and
/// to its query (feed, type and time range), so it cannot be replayed by another credential, for another account or
/// for another query, and its position cannot be read or moved. Queries still filter by account and readable groups
/// on their own; the cursor only says where to go on.
/// </summary>
public sealed class ApiCursors(InstanceKeys instance)
{
    private const string ChangesFeed = "changes";

    private const string SamplesFeed = "samples";

    // A browser grant's cursors carry this prefix, so no cursor issued to a credential opens for a grant or back.
    private const string BrowserPrefix = "browser-";

    /// <summary>A change position and when its client was last caught up (Unix seconds).</summary>
    public string SealChanges(Guid credentialId, long afterSeq, long caughtUpAt) =>
        CursorCipher.Seal(instance.Pepper, Scope(ChangesFeed, credentialId), afterSeq, caughtUpAt);

    public bool TryOpenChanges(Guid credentialId, string text, out long afterSeq, out long caughtUpAt) =>
        CursorCipher.TryOpen(instance.Pepper, Scope(ChangesFeed, credentialId), text, out afterSeq, out caughtUpAt);

    public string SealChanges(SealedReader reader, long afterSeq, long caughtUpAt) =>
        CursorCipher.Seal(instance.Pepper, Scope(ChangesFeed, reader), afterSeq, caughtUpAt);

    public bool TryOpenChanges(SealedReader reader, string text, out long afterSeq, out long caughtUpAt) =>
        CursorCipher.TryOpen(instance.Pepper, Scope(ChangesFeed, reader), text, out afterSeq, out caughtUpAt);

    public string SealSamples(SealedReader reader, SampleRange range, long startUs, long changeSeq) =>
        CursorCipher.Seal(instance.Pepper, SamplesScope(reader, range), startUs, changeSeq);

    public bool TryOpenSamples(SealedReader reader, SampleRange range, string text, out long startUs, out long changeSeq) =>
        CursorCipher.TryOpen(instance.Pepper, SamplesScope(reader, range), text, out startUs, out changeSeq);

    public override string ToString() => nameof(ApiCursors);

    // A credential's scopes are the same bytes as before browser grants existed, so cursors already handed out stay valid.
    private static byte[] Scope(string feed, Guid credentialId) => Writer(feed, credentialId).ToArray();

    private static byte[] Scope(string feed, SealedReader reader) => Writer(feed, reader).ToArray();

    private static byte[] SamplesScope(SealedReader reader, SampleRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return Writer(SamplesFeed, reader).Add(range.Type).Add(range.FromUs).Add(range.ToUs).ToArray();
    }

    private static CanonicalWriter Writer(string feed, SealedReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return Writer(reader.Kind == SealedReaderKind.BrowserGrant ? BrowserPrefix + feed : feed, reader.Id);
    }

    private static CanonicalWriter Writer(string feed, Guid id) => new CanonicalWriter().Add(Vs1Suite.Name).Add(feed).Add(id);
}
