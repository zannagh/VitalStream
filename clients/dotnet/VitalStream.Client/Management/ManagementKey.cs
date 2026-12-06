// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Http;

namespace VitalStream.Client.Management;

/// <summary>A webhook management key (<c>vsm_&lt;id&gt;_&lt;secret&gt;</c>). <see cref="ToString"/> shows only the id.</summary>
public sealed class ManagementKey
{
    private ManagementKey(Guid id, string token)
    {
        Id = id;
        Token = token;
    }

    /// <summary>Gets the key's id, the first part. It is not secret.</summary>
    public Guid Id { get; }

    internal string Token { get; }

    /// <summary>Reads a management key. The message of a failure never holds the text.</summary>
    public static ManagementKey Parse(string text)
    {
        var (id, token) = BearerToken.Parse(text, "vsm", "a management key");
        return new ManagementKey(id, token);
    }

    /// <inheritdoc/>
    public override string ToString() => $"ManagementKey({Id:N})";
}
