// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Starts creating an account, with an invite code or (when public sign-up is on) without one.</summary>
public sealed record SignUpStart(string? InviteCode, string? Name);
