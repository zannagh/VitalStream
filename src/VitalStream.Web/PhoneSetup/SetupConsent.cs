// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneSetup;

/// <summary>The health-data consent at setup under phone keys: agreed, to the version shown.</summary>
public sealed record SetupConsent(bool Consent, string? ConsentVersion);
