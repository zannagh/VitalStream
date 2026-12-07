// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>How a step of a move to phone keys ended.</summary>
public enum PhoneMoveOutcome
{
    /// <summary>Done.</summary>
    Done,

    /// <summary>No move under way for this account, phone or id.</summary>
    NotFound,

    /// <summary>The request is malformed.</summary>
    BadRequest,

    /// <summary>The move code is wrong, used or expired.</summary>
    BadCode,

    /// <summary>The account does not hold server-made keys the anchor vouches for, or they changed since the start.</summary>
    NotServerKeys,

    /// <summary>The account has API keys, webhooks or management keys; their re-approval comes with a later version.</summary>
    HasClients,

    /// <summary>Another phone is paired; moving makes one phone the account's only one.</summary>
    OtherDevices,

    /// <summary>
    /// Rows are stored in a context group the server manifest does not list (context data is off), whose keys the phone
    /// would not get: turn context data on, or delete those rows, then move.
    /// </summary>
    ContextRows,

    /// <summary>The web session that started the move is locked; start again.</summary>
    Locked,

    /// <summary>The change 2 or the seals break a rule; see the reason.</summary>
    Refused,

    /// <summary>The anchor does not allow it now.</summary>
    Unavailable,
}
