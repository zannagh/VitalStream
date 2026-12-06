// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// A group key the phone sealed to a browser reader's key: HPKE with the <c>receiver-wrap</c> info and the grant id in
/// place of a credential id. Opaque here; the server holds no key that opens it.
/// </summary>
public sealed class BrowserGrantWrap
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid GrantId { get; set; }

    public TypeGroup Group { get; set; }

    public long GroupEpoch { get; set; }

    public required byte[] Enc { get; set; }

    public required byte[] Ciphertext { get; set; }
}
