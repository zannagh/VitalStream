// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>One group key sealed to the browser key (HPKE <c>receiver-wrap</c>, the grant id as the credential id).</summary>
public sealed record BrowserGrantWrapUpload(Guid WrapId, string? Group, long GroupEpoch, byte[]? Enc, byte[]? Ciphertext)
{
    public override string ToString() => nameof(BrowserGrantWrapUpload);
}
