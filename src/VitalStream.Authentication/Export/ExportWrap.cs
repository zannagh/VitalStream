// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>The recovery wrap of the root key: it opens with the recovery code alone (no pepper), offline.</summary>
public sealed record ExportWrap(Guid Id, int KeyEpoch, string Kdf, byte[]? Salt, byte[] Nonce, byte[] Ciphertext);
