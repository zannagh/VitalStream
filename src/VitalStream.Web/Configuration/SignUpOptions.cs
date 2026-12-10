// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Configuration;

/// <summary>Settings under <c>VitalStream:SignUp</c>. Read when a sign-up starts and when it finishes.</summary>
public sealed class SignUpOptions
{
    public const string SectionName = "VitalStream:SignUp";

    /// <summary>Whether people the owner did not invite may create an account. Off unless the operator turns it on.</summary>
    public bool PublicEnabled { get; set; }

    /// <summary>What the sign-in page and <c>/auth/instance</c> tell people about getting an account.</summary>
    public SignUpMode Mode => PublicEnabled ? SignUpMode.Open : SignUpMode.Invite;
}
