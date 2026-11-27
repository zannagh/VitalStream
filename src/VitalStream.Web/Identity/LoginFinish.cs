// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;

namespace VitalStream.Web.Identity;

/// <summary>The browser's answer to a sign-in ceremony.</summary>
public sealed record LoginFinish(string? Ceremony, AuthenticatorAssertionRawResponse? Credential);
