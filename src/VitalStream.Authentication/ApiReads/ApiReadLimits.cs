// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.ApiReads;

/// <summary>How much one API read may load and decrypt.</summary>
public static class ApiReadLimits
{
    public const int DefaultPageSize = 100;

    public const int MaxPageSize = 500;

    /// <summary>
    /// A stored ciphertext longer than an upload may send stays in the database and is reported as too large, so a row
    /// someone enlarged in the database cannot make a read load or decrypt it.
    /// </summary>
    public const int MaxCiphertextBytes = Uploads.BatchRules.MaxSampleCiphertext;

    /// <summary>
    /// How much ciphertext one unit of the row budget pays for. A row costs one unit per started unit of its
    /// ciphertext, so a page of large samples (ECG, workout routes) loads no more bytes than a page of small ones.
    /// </summary>
    public const int BytesPerRowUnit = 8 * 1024;

    /// <summary>What the largest readable row costs; also the least any read is charged, so a page always fits one row.</summary>
    public const int MaxRowUnits = (MaxCiphertextBytes + BytesPerRowUnit - 1) / BytesPerRowUnit;

    /// <summary>
    /// The most a database statement of an API read may take. A query that would walk too much is cancelled and the
    /// request fails, rather than holding a connection.
    /// </summary>
    public const string StatementTimeout = "5s";

    /// <summary>A stored key wrap longer than this (nonce and ciphertext together, or its salt or KDF description alone) is not loaded and does not open.</summary>
    public const int MaxKeyWrapBytes = 256;

    /// <summary>What listing types or the sync status costs against the credential's row budget.</summary>
    public const int CatalogCost = 100;

    /// <summary>
    /// A change cursor whose client was last caught up longer ago than this is refused: deletions older than the
    /// tombstone lifetime are purged and could no longer reach it. A day short of that lifetime, for the purge's pace.
    /// </summary>
    public static readonly TimeSpan ChangeCursorLifetime = Uploads.DeletedSamplePurge.TombstoneLifetime - TimeSpan.FromDays(1);

    /// <summary>What a page of <paramref name="limit"/> rows is charged before it is read.</summary>
    public static int PageCost(int limit) => Math.Max(limit, MaxRowUnits);

    /// <summary>What a row costs against the budget: one unit per started <see cref="BytesPerRowUnit"/> of loaded ciphertext, at least one.</summary>
    public static int RowUnits(int loadedBytes) => Math.Max(1, (loadedBytes + BytesPerRowUnit - 1) / BytesPerRowUnit);
}
