// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>One sealed sample of a batch: the plaintext columns its AAD binds, and the nonce and ciphertext the server never opens.</summary>
public sealed record SampleUpload(Guid Uuid, string Type, long StartUs, long EndUs, Guid SourceId, int PayloadVersion, byte[] Nonce, byte[] Ciphertext)
{
    public override string ToString() => nameof(SampleUpload);
}
