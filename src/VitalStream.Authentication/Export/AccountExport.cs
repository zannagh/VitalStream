// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto;

namespace VitalStream.Authentication.Export;

/// <summary>
/// The account's data as a ZIP, streamed: <c>account.json</c> (<see cref="ExportAccount"/>), the live samples in
/// <c>samples-NNNN.ndjson</c> (<see cref="SamplesPerFile"/> per file), the data keys in <c>data-keys.ndjson</c>, and a
/// <c>README.txt</c> on how to open them. Nothing is decrypted on the server: payloads, data keys, group keys and the
/// identity key stay exactly as sealed, and the root key comes only as its recovery wrap, which the owner opens offline
/// with the recovery code. The passphrase wrap (useless without the instance pepper) and API credentials' key material
/// are left out. Everything is read in one repeatable-read snapshot; a transient database error ends the export rather
/// than repeating it into a half-written stream, and so does its deadline. How many may run is decided by
/// <see cref="ExportSlots"/>.
/// </summary>
public sealed class AccountExport(BoundContextFactory contexts, IOptions<ExportOptions> options, TimeProvider time)
{
    public const string Format = "vitalstream-export-1";

    public const int SamplesPerFile = 50_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly ReadOnlyMemory<byte> NewLine = "\n"u8.ToArray();

    /// <summary>
    /// Writes the export to <paramref name="output"/>. After <see cref="ExportOptions.Deadline"/> it is cancelled
    /// (<see cref="OperationCanceledException"/>): the snapshot transaction is rolled back and released, and the caller
    /// breaks the download off.
    /// </summary>
    public async Task WriteAsync(Guid userId, Stream output, CancellationToken requestAborted)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        deadline.CancelAfter(options.Value.Deadline);
        var cancellationToken = deadline.Token;
        await using var outer = contexts.For(userId);
        await DamagedRows.MarkAsync(outer, userId, cancellationToken);
        var attempts = 0;
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Bytes already sent cannot be taken back: a retry would append a second archive to the first.
            if (++attempts > 1)
            {
                throw new IOException("The export was interrupted.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            await using var sink = new DrainingStream(output);
            var zip = await ZipArchive.CreateAsync(sink, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);
            await using (zip)
            {
                await WriteEntryAsync(zip, sink, "README.txt", Encoding.UTF8.GetBytes(ExportReadme.Text), cancellationToken);
                var account = JsonSerializer.SerializeToUtf8Bytes(await AccountAsync(context, cancellationToken), Json);
                await WriteEntryAsync(zip, sink, "account.json", account, cancellationToken);
                await WriteSamplesAsync(zip, sink, context, cancellationToken);
                await WriteLinesAsync(zip, sink, "data-keys.ndjson", DataKeys(context), cancellationToken);
            }

            await sink.DrainAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    private static async Task WriteEntryAsync(ZipArchive zip, DrainingStream sink, string name, byte[] content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using (var stream = await zip.CreateEntry(name, CompressionLevel.Fastest).OpenAsync(cancellationToken))
        {
            await stream.WriteAsync(content, cancellationToken);
        }

        await sink.DrainAsync(cancellationToken);
    }

    private static async Task WriteLinesAsync<T>(ZipArchive zip, DrainingStream sink, string name, IAsyncEnumerable<T> rows, CancellationToken cancellationToken)
    {
        await using (var stream = await zip.CreateEntry(name, CompressionLevel.Fastest).OpenAsync(cancellationToken))
        {
            await foreach (var row in rows.WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await JsonSerializer.SerializeAsync(stream, row, Json, cancellationToken);
                await stream.WriteAsync(NewLine, cancellationToken);
                await sink.DrainAsync(cancellationToken);
            }
        }

        await sink.DrainAsync(cancellationToken);
    }

    // Samples first, data keys after: a data key is stored before its samples, so every key a sample names is written.
    private static async Task WriteSamplesAsync(ZipArchive zip, DrainingStream sink, VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        var file = 0;
        var after = long.MinValue;
        while (true)
        {
            // Keyset pages along the change sequence, which is unique per row; the snapshot keeps them stable.
            var floor = after;
            var page = context.Samples.AsNoTracking()
                .Where(s => s.DeletedAt == null && s.ChangeSeq > floor)
                .OrderBy(s => s.ChangeSeq)
                .Take(SamplesPerFile);
            var positions = await page.Select(s => s.ChangeSeq).ToListAsync(cancellationToken);
            if (positions.Count == 0)
            {
                return;
            }

            await WriteLinesAsync(zip, sink, $"samples-{++file:D4}.ndjson", Samples(page), cancellationToken);
            after = positions[^1];
        }
    }

    private static IAsyncEnumerable<ExportSample> Samples(IQueryable<Sample> page) =>
        page.Select(s => new ExportSample(
                s.Uuid, s.Type, TypeGroupNames.NameOf(s.Group), s.StartUs, s.EndUs, s.SourceId, s.PayloadVersion, s.DataKeyId, s.Nonce, s.Ciphertext, s.UploadedAt))
            .AsAsyncEnumerable();

    private static IAsyncEnumerable<ExportDataKey> DataKeys(VitalStreamDbContext context) =>
        context.DataKeys.AsNoTracking().OrderBy(k => k.Id)
            .Select(k => new ExportDataKey(k.Id, TypeGroupNames.NameOf(k.Group), k.GroupEpoch, k.HpkeEnc, k.WrappedDek, k.CommitTag))
            .AsAsyncEnumerable();

    private async Task<ExportAccount> AccountAsync(VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        var recovery = await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Recovery && w.KeyEpoch == user.KeyEpoch && w.Group == null)
            .Select(w => new ExportWrap(w.Id, w.KeyEpoch, w.Kdf, w.Salt, w.Nonce, w.Ciphertext))
            .SingleOrDefaultAsync(cancellationToken);
        var groupKeys = (await context.GroupKeys.AsNoTracking().OrderBy(g => g.Group).ThenBy(g => g.GroupEpoch).ToListAsync(cancellationToken))
            .Select(g => new ExportGroupKey(TypeGroupNames.NameOf(g.Group), g.GroupEpoch, g.PublicKey, g.WrappedPrivateKey))
            .ToList();
        var devices = await context.Devices.AsNoTracking().OrderBy(d => d.CreatedAt)
            .Select(d => new ExportDevice(d.Id, d.Model, d.OsVersion, d.CreatedAt, d.RevokedAt))
            .ToListAsync(cancellationToken);
        var credentials = await context.ApiCredentials.AsNoTracking().OrderBy(c => c.CreatedAt)
            .Select(c => new ExportCredential(c.Id, c.Name, c.Scopes, c.CreatedAt, c.ExpiresAt, c.RevokedAt))
            .ToListAsync(cancellationToken);
        return new ExportAccount(
            Format,
            Vs1Suite.Name,
            user.Id,
            user.Name,
            user.CreatedAt,
            time.GetUtcNow(),
            user.KeyEpoch,
            user.ConsentVersion,
            user.ConsentedAt,
            user.IdentityPublicKey,
            user.WrappedIdentityKey,
            user.Manifest,
            recovery,
            groupKeys,
            devices,
            credentials);
    }
}
