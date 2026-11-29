// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>The key that encrypts the Apple key ring at rest, derived from the instance pepper. Lives only in the key ring's own container.</summary>
public sealed class AppleKeyRingKey(byte[] value)
{
    public const string Label = "apple-keyring";

    internal byte[] Value { get; } = value;

    public override string ToString() => nameof(AppleKeyRingKey);
}
