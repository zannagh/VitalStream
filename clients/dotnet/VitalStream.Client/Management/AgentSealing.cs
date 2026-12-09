// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Client.Crypto;
using VitalStream.Client.Records;

namespace VitalStream.Client.Management;

/// <summary>
/// Opens the agent's group keys and locks those of the chosen groups to a receiver, as manage.py does. When the account's
/// phone holds the keys (<see cref="ManagementKeys.AwaitsPhone"/>) there is nothing to lock: the webhook is made without
/// wraps and waits for the phone's approval.
/// </summary>
internal static class AgentSealing
{
    public static (Guid CredentialId, List<AgentWrap> Wraps) Seal(
        ManagementKeys keys, ReceiverKey agent, string receiverPublicKey, IReadOnlyList<string> groups)
    {
        var receiver = PublicKeyBytes(receiverPublicKey);
        if (keys.AwaitsPhone)
        {
            return (Guid.NewGuid(), []);
        }

        var missing = groups.Except(keys.Groups.Select(g => g.Group), StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            throw new ArgumentException("The management key holds no keys for: " + string.Join(", ", missing), nameof(groups));
        }

        var credential = Guid.NewGuid();
        var wraps = new List<AgentWrap>();
        foreach (var wrap in keys.Groups.Where(g => groups.Contains(g.Group, StringComparer.Ordinal)))
        {
            var groupKey = Hpke.Open(agent.PrivateKeyBytes, wrap.Enc, Info(keys, wrap.WrapId, keys.CredentialId, wrap), wrap.Ciphertext);
            try
            {
                var wrapId = Guid.NewGuid();
                var (enc, ciphertext) = Hpke.Seal(receiver, Info(keys, wrapId, credential, wrap), groupKey);
                wraps.Add(new AgentWrap(wrapId, wrap.Group, wrap.GroupEpoch, enc, ciphertext));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(groupKey);
            }
        }

        return (credential, wraps);
    }

    internal static byte[] Info(ManagementKeys keys, Guid wrapId, Guid owner, AgentWrap wrap) =>
        Canon.Encode("VS1", "receiver-wrap", keys.UserId, wrapId, owner, (long)keys.KeyEpoch, wrap.Group, (long)wrap.GroupEpoch);

    private static byte[] PublicKeyBytes(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new byte[32];
        return Convert.TryFromBase64String(text.Trim(), bytes, out var written) && written == bytes.Length
            ? bytes
            : throw new ArgumentException("The receiver's public key is not 32 bytes in base64.", nameof(text));
    }
}
