// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using VitalStream.Client.Crypto;

namespace VitalStream.Client.Webhooks;

/// <summary>A webhook's signing secret (<c>vsw_&lt;id&gt;_&lt;secret&gt;</c>). <see cref="ToString"/> shows only the id.</summary>
public sealed partial class WebhookSecret
{
    private readonly byte[] signingKey;
    private readonly string text;

    private WebhookSecret(Guid id, byte[] secret, string text)
    {
        Id = id;
        this.text = text;
        signingKey = Primitives.Hkdf(secret, Canon.Encode("VS1", "webhook-sign", id));
        CryptographicOperations.ZeroMemory(secret);
    }

    /// <summary>Gets the webhook credential's id, the first part of the secret. It is not secret.</summary>
    public Guid Id { get; }

    internal byte[] SigningKey => signingKey;

    /// <summary>Reads a signing secret. The message of a failure never holds the text.</summary>
    public static WebhookSecret Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var match = Shape().Match(text.Trim());
        var secret = new byte[32];
        if (!match.Success || !Base64Url.TryDecodeFromChars(match.Groups[2].ValueSpan, secret, out var written) || written != secret.Length)
        {
            throw new FormatException("Not a webhook signing secret (vsw_<32 hex>_<43 characters>).");
        }

        return new WebhookSecret(Guid.ParseExact(match.Groups[1].Value, "N"), secret, match.Value);
    }

    /// <summary>The secret's text, to move into the receiver's secret store. Never print or log it.</summary>
    public string Reveal() => text;

    /// <inheritdoc/>
    public override string ToString() => $"WebhookSecret({Id:N})";

    [GeneratedRegex("^vsw_([0-9a-f]{32})_([A-Za-z0-9_-]{43})$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
