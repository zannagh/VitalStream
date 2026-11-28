// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;

namespace VitalStream.Web.Identity;

/// <summary>The browser's answer to a registration ceremony.</summary>
public sealed record RegistrationFinish(string? Ceremony, AuthenticatorAttestationRawResponse? Credential);
