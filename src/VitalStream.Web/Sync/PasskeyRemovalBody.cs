// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>The pinned phone's signed removal of a passkey: when it signed, and the upload key's signature.</summary>
public sealed record PasskeyRemovalBody(long AtMs, byte[]? Signature)
{
    public override string ToString() => nameof(PasskeyRemovalBody);
}
