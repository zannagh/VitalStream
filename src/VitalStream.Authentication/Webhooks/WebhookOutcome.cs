// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public enum WebhookOutcome
{
    Done,

    NotFound,

    /// <summary>The session holds no current keys (locked, or opened before a key change).</summary>
    NoKeys,

    /// <summary>A group key changed meanwhile; asking again picks the change up.</summary>
    KeysChanged,

    /// <summary>The account has as many webhooks as it may have.</summary>
    TooMany,

    /// <summary>Too many webhooks or new secrets were made today.</summary>
    TooOften,

    /// <summary>The operator does not allow the address's port.</summary>
    PortRefused,

    /// <summary>The stored row fails its integrity tag: it can only be deleted.</summary>
    Tampered,
}
