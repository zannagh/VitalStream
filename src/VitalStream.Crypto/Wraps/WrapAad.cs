// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// AAD of a <c>key_wraps</c> row: <c>canon("VS1", "wrap", user_id, wrap_id, kind, key_epoch, target, group_epoch,
/// kdf, pepper_id)</c>. <c>kind</c> is <c>passphrase</c>, <c>recovery</c> or <c>credential</c>; <c>target</c> is
/// <c>root</c> or a group name; <c>group_epoch</c> is 0 for the root key; <c>kdf</c> is the nested encoding from
/// <see cref="KdfParameters"/>; <c>pepper_id</c> is empty when no pepper is mixed in.
/// </summary>
internal static class WrapAad
{
    public const string PassphraseKind = "passphrase";

    public const string RecoveryKind = "recovery";

    public const string CredentialKind = "credential";

    public const string RootTarget = "root";

    public static byte[] Build(
        WrapHeader header,
        string kind,
        string target,
        long groupEpoch,
        byte[] kdfField,
        string pepperId)
    {
        ArgumentNullException.ThrowIfNull(header);
        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.WrapLabel)
            .Add(header.UserId)
            .Add(header.WrapId)
            .AddAscii(kind)
            .Add(header.KeyEpoch)
            .AddAscii(target)
            .Add(groupEpoch)
            .Add(kdfField)
            .Add(pepperId)
            .ToArray();
    }
}
