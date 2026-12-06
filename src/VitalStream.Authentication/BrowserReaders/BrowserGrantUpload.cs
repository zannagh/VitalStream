// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>What the phone sends for an approved request: the QR's secret, the signed grant and one wrap per group.</summary>
public sealed record BrowserGrantUpload(Guid RequestId, byte[]? Secret, byte[]? Grant, IReadOnlyList<BrowserGrantWrapUpload>? Wraps)
{
    public override string ToString() => nameof(BrowserGrantUpload);
}
