// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Contracts.Api;

/// <summary>Where a queued write stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApiWriteStatus>))]
public enum ApiWriteStatus
{
    /// <summary>Waiting for the phone.</summary>
    Pending,

    /// <summary>The phone has fetched it and may be asking its owner.</summary>
    Leased,

    /// <summary>The phone reports it applied; see <c>verified</c>.</summary>
    Applied,

    /// <summary>The phone or its owner refused it.</summary>
    Rejected,

    /// <summary>Not applied within its lifetime.</summary>
    Expired,
}
