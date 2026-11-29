// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Apple;

/// <summary>The account's linked Apple account. The address is informational; a private relay address is marked as one.</summary>
public sealed record AppleStatusView(bool Linked, string? Email, bool IsPrivateEmail, DateTimeOffset? LinkedAt);
