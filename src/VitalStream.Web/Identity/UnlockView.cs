// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Whether the session holds the keys, and whether its passphrase is recent enough for a sensitive action.</summary>
public sealed record UnlockView(bool Unlocked, bool RecentPassphrase);
