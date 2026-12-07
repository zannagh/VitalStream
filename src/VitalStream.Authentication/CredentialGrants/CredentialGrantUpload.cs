// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>What the phone sends to re-approve an API reader or webhook key: the signed grant and one wrap per group.</summary>
public sealed record CredentialGrantUpload(Guid CredentialId, byte[]? Grant, IReadOnlyList<BrowserGrantWrapUpload>? Wraps)
{
    public override string ToString() => nameof(CredentialGrantUpload);
}
