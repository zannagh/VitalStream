// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The server's confirmation of phone-signed manifests: the counter and SHA-256 of the account's newest stored one. It
/// confirms every manifest up to that counter.
/// </summary>
public sealed record PhoneManifestReceipt(long Counter, byte[] Hash);
