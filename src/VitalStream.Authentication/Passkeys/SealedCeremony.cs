// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// A started ceremony: the sealed handle goes to the page, the binding into a short-lived <c>__Host-</c> cookie. Only a
/// request with both can finish it.
/// </summary>
public sealed record SealedCeremony(string Handle, string Binding);
