// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;

namespace VitalStream.Authentication.Passkeys;

/// <summary>A passkey sign-in in progress.</summary>
public sealed record LoginCeremony(AssertionOptions Options);
