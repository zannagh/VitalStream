// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>
/// The explicit consent to processing health data (GDPR Art. 9(2)(a)) asked for at account setup. The wording is a
/// PLACEHOLDER to be replaced by the final, reviewed text before release; a new wording needs a new
/// <see cref="Version"/>, which is what the account records.
/// </summary>
public static class ConsentText
{
    public const string Version = "placeholder-2026-11";

    public const string Text =
        "PLACEHOLDER, not the final wording. I explicitly consent to this server storing and processing health data " +
        "about me (GDPR Art. 9(2)(a)) that I upload from my devices, so that I and the clients I authorise can read it. " +
        "I can withdraw this consent at any time; processing then stops at once and my data is deleted after a 7-day grace period.";
}
