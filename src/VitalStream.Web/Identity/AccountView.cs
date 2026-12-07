// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>The signed-in account.</summary>
public sealed record AccountView(Guid Id, string Name, bool IsOwner, bool PhoneMoveAllowed = false);
