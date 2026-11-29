// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.ApiReads;

/// <summary>How much one API read may load and decrypt.</summary>
public static class ApiReadLimits
{
    public const int DefaultPageSize = 100;

    public const int MaxPageSize = 500;

    /// <summary>
    /// A stored ciphertext longer than this stays in the database and is reported as too large, so a row someone
    /// enlarged cannot make a read load or decrypt it. Uploads allow more; normal payloads are far smaller.
    /// </summary>
    public const int MaxCiphertextBytes = 8 * 1024;

    /// <summary>What listing types or the sync status costs against the credential's row budget.</summary>
    public const int CatalogCost = 100;

    /// <summary>
    /// How far before a range's start a range query looks for samples that began earlier and still overlap it, so the
    /// query reads at most this much history before the range. A longer sample that starts earlier is still in the
    /// change feed and readable by its id.
    /// </summary>
    public const long MaxSampleSpanUs = 31L * 24 * 60 * 60 * 1_000_000;

    /// <summary>
    /// A change cursor whose client was last caught up longer ago than this is refused: deletions older than the
    /// tombstone lifetime are purged and could no longer reach it. A day short of that lifetime, for the purge's pace.
    /// </summary>
    public static readonly TimeSpan ChangeCursorLifetime = Uploads.DeletedSamplePurge.TombstoneLifetime - TimeSpan.FromDays(1);
}
