// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Sessions;

namespace VitalStream.Authentication.Apple;

/// <summary>The outcome, and for a sign-in the new session to set.</summary>
public sealed record AppleResult(AppleOutcome Outcome, IssuedSession? Session = null);
