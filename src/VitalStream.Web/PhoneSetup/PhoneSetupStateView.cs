// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneSetup;

/// <summary>
/// <c>GET /account/setup</c> for an account set up under phone keys: <paramref name="State"/> is <c>awaiting_phone</c>,
/// <c>phone_paired</c> or <c>ready</c>; whether the current consent is given, and its version and text; and the phone that
/// enrolled, so the owner sees which one it was.
/// </summary>
public sealed record PhoneSetupStateView(
    string State,
    bool Consented,
    string ConsentVersion,
    string ConsentText,
    string? PhoneModel,
    DateTimeOffset? PhoneEnrolledAt);
