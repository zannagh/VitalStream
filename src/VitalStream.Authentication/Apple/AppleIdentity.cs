// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>
/// What a verified identity token says. <see cref="Subject"/> identifies the Apple user; the email address is
/// informational only and never used to find an account.
/// </summary>
/// <param name="Subject">Apple's user identifier (<c>sub</c>), stable within the developer team.</param>
/// <param name="Email">The shared address, if the user shared one.</param>
/// <param name="IsPrivateEmail">Whether <paramref name="Email"/> is a private relay address.</param>
public sealed record AppleIdentity(string Subject, string? Email, bool IsPrivateEmail);
