// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The answer of <c>GET /sync/v1/phone-manifest/chain?after=N</c>: the account's phone-signed manifests after counter N,
/// oldest first, at most <c>PhoneManifestHistory.MaxPerPage</c>, all on the chain that ends in the newest manifest the anchor
/// vouches for, whose counter is <paramref name="HeadCounter"/> (0 while the account has none). A reader behind by more asks
/// again after the last one, and checks every manifest against its own pin, the newest against <c>GET /phone-manifest</c>.
/// </summary>
public sealed record PhoneManifestChainView(IReadOnlyList<byte[]> Manifests, long HeadCounter);
