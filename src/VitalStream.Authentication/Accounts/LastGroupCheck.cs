// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Checks the re-typed last group of a new recovery code, keeping only that group's hash. As when the code is parsed,
/// case and surrounding spaces do not matter, and O, I and L read as 0, 1 and 1.
/// </summary>
public sealed class LastGroupCheck(string formattedCode)
{
    private readonly byte[] hash = Hash(formattedCode[(formattedCode.LastIndexOf('-') + 1)..]);

    /// <summary>Gets the wrong answers so far.</summary>
    public int Failures { get; private set; }

    public bool Matches(string? typed)
    {
        var matches = CryptographicOperations.FixedTimeEquals(Hash(typed ?? string.Empty), hash);
        Failures += matches ? 0 : 1;
        return matches;
    }

    public override string ToString() => nameof(LastGroupCheck);

    private static byte[] Hash(string group) => SHA256.HashData(Encoding.UTF8.GetBytes(
        group.Trim().ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1')));
}
