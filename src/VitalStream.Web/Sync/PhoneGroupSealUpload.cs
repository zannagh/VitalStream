// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Web.Sync;

/// <summary>The body of <c>POST /sync/v1/phone-manifest/seals</c>: group keys sealed under the root key, for groups to add.</summary>
public sealed record PhoneGroupSealUpload(IReadOnlyList<MoveSeal>? Seals);
