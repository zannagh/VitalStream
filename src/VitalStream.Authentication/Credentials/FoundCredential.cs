// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>A credential as looked up by its id alone, with the key epoch its account has now.</summary>
internal sealed record FoundCredential(ApiCredential Credential, int? AccountEpoch);
