// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>Whether the instance has an owner, and the new setup token if one was issued.</summary>
public sealed record SetupTokenOutcome(bool Claimed, string? Token);
