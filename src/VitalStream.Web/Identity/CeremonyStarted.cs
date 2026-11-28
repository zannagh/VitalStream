// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>The handle of a ceremony and the options the browser passes to WebAuthn.</summary>
/// <typeparam name="T">Creation or request options.</typeparam>
public sealed record CeremonyStarted<T>(string Ceremony, T Options);
