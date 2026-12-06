// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Crypto.ReaderGrants;

public sealed class BrowserGrantException(BrowserGrantRefusal refusal)
    : CryptographicException($"The browser grant was refused: {refusal}.")
{
    public BrowserGrantRefusal Refusal { get; } = refusal;
}
