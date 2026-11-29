// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Contracts.Api;

/// <summary>Whether a sample's payload could be returned.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PayloadStatus>))]
public enum PayloadStatus
{
    /// <summary>Decrypted and returned in <c>payload</c>.</summary>
    Ok,

    /// <summary>Its ciphertext is larger than the API returns; it was not loaded or decrypted.</summary>
    TooLarge,

    /// <summary>It did not decrypt with the credential's keys, or is not UTF-8 text.</summary>
    Unreadable,
}
