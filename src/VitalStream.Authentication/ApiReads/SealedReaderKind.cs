// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.ApiReads;

/// <summary>Whose wraps a sealed read hands out.</summary>
public enum SealedReaderKind
{
    /// <summary>An API credential with no grant in force: it is served no wraps.</summary>
    Credential,

    /// <summary>A browser reader grant: wraps in <c>browser_grant_wraps</c>, made by the phone (docs/web-reading.md).</summary>
    BrowserGrant,

    /// <summary>
    /// An API credential re-approved by the phone after the move to phone keys: the wraps of its grant in
    /// <c>credential_grant_wraps</c>. Only <c>CredentialGrantAccess</c> makes such a reader, after checking the grant.
    /// </summary>
    CredentialGrant,
}
