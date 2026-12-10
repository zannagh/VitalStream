// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Web.Configuration;

/// <summary>How a person without an account gets one on this instance.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SignUpMode>))]
public enum SignUpMode
{
    /// <summary>Anyone may create an account.</summary>
    [JsonStringEnumMemberName("open")]
    Open,

    /// <summary>An invite code from the owner is needed.</summary>
    [JsonStringEnumMemberName("invite")]
    Invite,
}
