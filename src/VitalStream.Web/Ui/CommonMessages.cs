// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui;

/// <summary>The words for refusals that mean the same on every page.</summary>
public static class CommonMessages
{
    public const string FreshSignIn = "This needs a sign-in from the last 10 minutes. Sign out under Sessions, then sign in again.";

    public const string PhoneKeys = "Your keys are on your phone, so this is done in the app on your iPhone.";

    /// <summary>After a leaked revoke: the server cannot change the group keys, the phone can.</summary>
    public const string NewKeysOnPhone =
        "Only your iPhone can give your data groups new keys: in the app, under Keys on this iPhone, make a new recovery kit.";

    public static string For(int status) => status switch
    {
        StatusCodes.Status429TooManyRequests => "Too many attempts. Wait a few minutes, then try again.",
        StatusCodes.Status503ServiceUnavailable => "The server is busy. Try again in a few seconds.",
        StatusCodes.Status401Unauthorized => "Your session has ended. Sign in again.",
        _ => "That did not work. Reload the page and try again.",
    };
}
