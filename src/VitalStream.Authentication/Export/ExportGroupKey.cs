// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>One epoch of a group key: the public half, and the private half sealed under the root key.</summary>
public sealed record ExportGroupKey(string Group, int GroupEpoch, byte[] PublicKey, byte[] WrappedPrivateKey);
