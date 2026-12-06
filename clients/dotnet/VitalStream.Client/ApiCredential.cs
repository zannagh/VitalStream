// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Http;

namespace VitalStream.Client;

/// <summary>An API credential (<c>vs_&lt;id&gt;_&lt;secret&gt;</c>). <see cref="ToString"/> shows only the id.</summary>
public sealed class ApiCredential
{
    private ApiCredential(Guid id, string token)
    {
        Id = id;
        Token = token;
    }

    /// <summary>Gets the credential's id, the first part. It is not secret.</summary>
    public Guid Id { get; }

    internal string Token { get; }

    /// <summary>Reads a credential. The message of a failure never holds the text.</summary>
    public static ApiCredential Parse(string text)
    {
        var (id, token) = BearerToken.Parse(text, "vs", "an API credential");
        return new ApiCredential(id, token);
    }

    /// <inheritdoc/>
    public override string ToString() => $"ApiCredential({Id:N})";
}
