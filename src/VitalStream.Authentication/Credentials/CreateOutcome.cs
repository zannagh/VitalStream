// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

public enum CreateOutcome
{
    Created,

    /// <summary>The account's phone holds the keys, and this kind of credential cannot be made for it on the web.</summary>
    NotForPhone,
}
