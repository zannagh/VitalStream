// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Starts claiming a fresh instance with the setup token from the server's data volume.</summary>
public sealed record ClaimStart(string? SetupToken, string? Name);
