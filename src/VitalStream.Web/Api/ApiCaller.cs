// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Api;

/// <summary>
/// The credential an API request authenticated as; set once by <see cref="ApiAuthMiddleware"/>. It holds the presented
/// secret for the request, to open the credential's group keys; the middleware zeroes it when the request ends. Data
/// reads must ask <see cref="CanRead"/>: a group counts only when the secret actually opens its newest key, never
/// because of the scopes text.
/// </summary>
public sealed class ApiCaller
{
    private ApiCredential? credential;

    private byte[]? secret;

    private IReadOnlyList<string> readable = [];

    private SealedReader? reader;

    public ApiCredential Credential => credential ?? throw new InvalidOperationException("The request has no credential.");

    public byte[] Secret => secret ?? throw new InvalidOperationException("The request has no credential.");

    /// <summary>Gets a value indicating whether a credential authenticated this request.</summary>
    public bool IsSet => credential is not null;

    /// <summary>Gets the groups whose newest key is wrapped for the credential, sorted by name.</summary>
    public IReadOnlyList<string> ReadableGroups => credential is null ? throw new InvalidOperationException("The request has no credential.") : readable;

    /// <summary>Gets what data reads may use: the credential, its secret and the readable groups.</summary>
    public ApiReadAccess Access => new(reader ?? SealedReader.Of(Credential), [.. ReadableGroups.Select(TypeGroupNames.Parse)]);

    public bool CanRead(string group) => credential is not null && readable.Contains(group, StringComparer.Ordinal);

    /// <summary>Sets the credential; <paramref name="sealedReader"/> is whom its wraps are served to (its own by default).</summary>
    public void Set(ApiCredential authenticated, byte[] presentedSecret, IReadOnlyList<string> readableGroups, SealedReader? sealedReader = null)
    {
        ArgumentNullException.ThrowIfNull(authenticated);
        ArgumentNullException.ThrowIfNull(presentedSecret);
        ArgumentNullException.ThrowIfNull(readableGroups);
        if (credential is not null)
        {
            throw new InvalidOperationException("The request already has a credential.");
        }

        (credential, secret, readable, reader) = (authenticated, presentedSecret, readableGroups, sealedReader);
    }

    public override string ToString() => nameof(ApiCaller);
}
