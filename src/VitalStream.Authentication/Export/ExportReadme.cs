// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>The fixed <c>README.txt</c> of every export.</summary>
public static class ExportReadme
{
    public const string Text =
        """
        VitalStream export (format vitalstream-export-1, crypto suite VS1)

        The server decrypted nothing for this file. Your health data is in it exactly as your phone sealed it,
        and only your recovery code opens it, on your own computer. Keep this file as safe as the code.

        Files
          account.json        the account, its keys as stored (sealed), phones and API credentials (no secrets)
          samples-NNNN.ndjson one live sample per line: type, times, source, payload version, data key id,
                              nonce and ciphertext (base64)
          data-keys.ndjson    one data key per line, sealed to a group key

        Opening it (the functions named are in VitalStream.Crypto, part of the open-source server)
          1. Recovery code -> root key: RootKeyWraps.UnwrapWithRecoveryCode with
             WrapHeader(userId, recoveryWrap.id, recoveryWrap.keyEpoch) and the wrap's salt, nonce and ciphertext.
          2. Root key -> group keys: RootKey.OpenPrivateKey(RootSealSlot.Group(userId, keyEpoch, group, groupEpoch),
             wrappedPrivateKey) for each entry of groupKeys (keyEpoch is the account's).
          3. Group key -> data key: DataKeySealer.Open(groupKey, DataKeyContext(userId, group, groupEpoch),
             SealedDataKey(hpkeEnc, wrappedDek, commitTag)).
          4. Data key -> payload: SamplePayloadCipher.Open(dataKey,
             SampleAad(userId, uuid, type, startUs, endUs, sourceId, payloadVersion), nonce || ciphertext).
             It returns the payload, versioned JSON, with its padding removed.
        Times are microseconds since 1970-01-01 UTC.
        """;
}
