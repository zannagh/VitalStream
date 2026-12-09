// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using VitalStream.Client.Api;
using VitalStream.Client.Http;
using VitalStream.Client.Json;
using VitalStream.Client.Records;
using VitalStream.Client.Writes;

namespace VitalStream.Client;

/// <summary>
/// Reads your data with an API credential and opens it with the credential's private key. The server never sees that
/// key. A 429 is retried with a growing delay. Every failure throws <see cref="VitalStreamApiException"/> (status 0 when
/// there was no answer, with the network error inside), except a cancellation, which stays an <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class VitalStreamClient
{
    /// <summary>The largest page the API gives.</summary>
    public const int MaxPageSize = 500;

    private readonly WriteSigner signer;

    private readonly ApiTransport transport;
    private readonly SealedRecordOpener opener;

    /// <summary>Initializes a new instance of the <see cref="VitalStreamClient"/> class.</summary>
    /// <param name="http">The HTTP client; reuse one per process.</param>
    /// <param name="baseAddress">The server, for example <c>https://your-server</c>.</param>
    /// <param name="credential">The API credential.</param>
    /// <param name="key">The private key whose public key the credential was made with.</param>
    /// <param name="userId">The account the records must belong to; the first page's account is kept when null.</param>
    /// <param name="options">How a 429 is retried.</param>
    public VitalStreamClient(HttpClient http, Uri baseAddress, ApiCredential credential, ReceiverKey key, Guid? userId = null, VitalStreamClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(key);
        transport = new ApiTransport(http, baseAddress, credential.Token, options);
        opener = new SealedRecordOpener(key, credential.Id, userId);
        signer = new WriteSigner(this, credential.Id, userId, options);
    }

    /// <summary>The credential's id, name, scopes, expiry and readable groups; the quickest check that it works.</summary>
    public Task<WhoAmI> GetMeAsync(CancellationToken cancellationToken = default) =>
        transport.GetAsync("me", ClientJsonContext.Default.WhoAmI, cancellationToken);

    /// <summary>The readable types that have samples.</summary>
    public async Task<IReadOnlyList<TypeSpan>> GetTypesAsync(CancellationToken cancellationToken = default) =>
        (await transport.GetAsync("types", ClientJsonContext.Default.TypeList, cancellationToken).ConfigureAwait(false)).Types;

    /// <summary>Per readable group, the latest sample end and when it was uploaded.</summary>
    public async Task<IReadOnlyList<GroupStatus>> GetSyncStatusAsync(CancellationToken cancellationToken = default) =>
        (await transport.GetAsync("sync-status", ClientJsonContext.Default.SyncStatus, cancellationToken).ConfigureAwait(false)).Groups;

    /// <summary>One page of samples of <paramref name="type"/> overlapping [<paramref name="fromUs"/>, <paramref name="toUs"/>).</summary>
    public async Task<RecordPage> GetSamplePageAsync(
        string type, long? fromUs = null, long? toUs = null, int? limit = null, string? cursor = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        var path = Query("samples", ("type", type), ("fromUs", Text(fromUs)), ("toUs", Text(toUs)), ("limit", Text(limit)), ("cursor", cursor));
        var page = await transport.GetAsync(path, ClientJsonContext.Default.SamplePageBody, cancellationToken).ConfigureAwait(false);
        return new RecordPage(opener.Open(page.Keys, page.Records), page.NextCursor);
    }

    /// <summary>All samples of <paramref name="type"/> in the range, page by page.</summary>
    public async IAsyncEnumerable<OpenedRecord> SamplesAsync(
        string type, long? fromUs = null, long? toUs = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string? cursor = null;
        do
        {
            var page = await GetSamplePageAsync(type, fromUs, toUs, MaxPageSize, cursor, cancellationToken).ConfigureAwait(false);
            foreach (var record in page.Records)
            {
                yield return record;
            }

            if (page.NextCursor is not null && page.NextCursor == cursor)
            {
                throw new VitalStreamApiException("The sample pages did not advance: the server sent the same cursor again.");
            }

            cursor = page.NextCursor;
        }
        while (cursor is not null);
    }

    /// <summary>One sample; null when the API says there is none with that id (its 404 without a body). Any other 404 throws.</summary>
    public async Task<OpenedRecord?> GetSampleAsync(Guid uuid, CancellationToken cancellationToken = default)
    {
        try
        {
            var page = await transport.GetAsync(SamplePath(uuid), ClientJsonContext.Default.SamplePageBody, cancellationToken).ConfigureAwait(false);
            return opener.Open(page.Keys, page.Records).FirstOrDefault();
        }
        catch (VitalStreamApiException exception) when (exception is { StatusCode: HttpStatusCode.NotFound, EmptyBody: true })
        {
            return null;
        }
    }

    /// <summary>
    /// Stores and deletes since <paramref name="cursor"/>, oldest first. Keep <see cref="ChangePage.NextCursor"/> for later.
    /// </summary>
    /// <exception cref="ChangeCursorExpiredException">The cursor is older than 30 days; start again without one.</exception>
    public async Task<ChangePage> GetChangesAsync(string? cursor = null, int? limit = null, CancellationToken cancellationToken = default)
    {
        var path = Query("changes", ("limit", Text(limit)), ("cursor", cursor));
        var page = await transport.GetAsync(path, ClientJsonContext.Default.ChangePageBody, cancellationToken).ConfigureAwait(false);
        return new ChangePage(opener.Open(page.Keys, page.Records), page.NextCursor, page.HasMore);
    }

    /// <summary>Pages of the change feed until it has no more; save each page's cursor once you handled the page.</summary>
    public async IAsyncEnumerable<ChangePage> ChangesAsync(string? cursor = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ChangePage page;
        do
        {
            page = await GetChangesAsync(cursor, MaxPageSize, cancellationToken).ConfigureAwait(false);
            if (page.HasMore && (string.IsNullOrEmpty(page.NextCursor) || page.NextCursor == cursor))
            {
                throw new VitalStreamApiException("The change feed did not advance: more changes, but no new cursor.");
            }

            yield return page;
            cursor = page.NextCursor;
        }
        while (page.HasMore);
    }

    /// <summary>Asks the owner's phone to write a sample. Needs a write scope.</summary>
    /// <remarks>With <see cref="VitalStreamClientOptions.SigningKey"/> set, the write is signed first (a value that is not finite throws).</remarks>
    public async Task<SampleWrite> WriteAsync(WriteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var signed = await signer.SignAsync(request, cancellationToken).ConfigureAwait(false);
        return await transport.SendJsonAsync(
            HttpMethod.Post, "writes", signed, ClientJsonContext.Default.WriteRequest, ClientJsonContext.Default.SampleWrite, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>A write or delete and how far it got.</summary>
    public Task<SampleWrite> GetWriteAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.GetAsync("writes/" + id.ToString("D"), ClientJsonContext.Default.SampleWrite, cancellationToken);

    /// <summary>Asks the owner's phone to delete a sample this credential wrote.</summary>
    public async Task<SampleWrite> DeleteSampleAsync(Guid uuid, CancellationToken cancellationToken = default)
    {
        var headers = await signer.DeleteHeadersAsync(uuid, cancellationToken).ConfigureAwait(false);
        return await transport.SendEmptyAsync(HttpMethod.Delete, SamplePath(uuid), ClientJsonContext.Default.SampleWrite, cancellationToken, headers)
            .ConfigureAwait(false);
    }

    private static string SamplePath(Guid uuid) => "samples/" + uuid.ToString("D");

    private static string? Text(long? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string Query(string path, params (string Name, string? Value)[] parameters)
    {
        var given = parameters.Where(p => p.Value is not null).Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value!)).ToList();
        return given.Count == 0 ? path : path + "?" + string.Join('&', given);
    }
}
