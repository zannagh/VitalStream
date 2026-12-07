// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A browser's request to become a reader of an account whose phone holds the keys (docs/web-reading.md). The browser
/// sends its X25519 public key and the SHA-256 of a one-time secret that only its QR shows; the phone proves it scanned
/// that QR by sending the secret with the grant. The phone takes the public key from the QR, never from here.
/// </summary>
public sealed class BrowserReaderRequest
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required byte[] PublicKey { get; set; }

    /// <summary>Gets or sets the SHA-256 of the 16-byte secret in the QR.</summary>
    public required byte[] SecretHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// Gets or sets the key the browser signs its sealed reads with, sealed under the instance pepper (<c>ReaderAuthKey</c>);
    /// derived from a secret the browser sent once. Null on requests made before reads were signed.
    /// </summary>
    public byte[]? SealedAuthKey { get; set; }

    /// <summary>
    /// Gets or sets which browser asked, in a few fixed words made from its user agent ("Firefox on macOS"), for the phone's
    /// approval screen; never the header itself. Null on requests made before it was kept.
    /// </summary>
    public string? Browser { get; set; }

    /// <summary>Gets or sets the grant that answered the request; null while it waits.</summary>
    public Guid? GrantId { get; set; }
}
