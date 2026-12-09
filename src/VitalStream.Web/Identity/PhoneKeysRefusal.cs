// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>
/// The refusal of what needs the passphrase or keys on the server, for an account whose phone holds the keys:
/// <c>409 {"reason":"phone_keys"}</c>, so a client tells the owner instead of asking for a passphrase that no longer exists.
/// </summary>
public static class PhoneKeysRefusal
{
    public const string Reason = "phone_keys";

    public static IResult Result() => Results.Json(new { reason = Reason }, statusCode: StatusCodes.Status409Conflict);
}
