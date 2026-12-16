// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>What someone who can write the database, or a lost anchor file, can make of a webhook.</summary>
public enum GuardState
{
    /// <summary>Nothing wrong; the control.</summary>
    Healthy,

    /// <summary>Deleted by the owner, then every row put back.</summary>
    PutBack,

    /// <summary>The webhook's row points at the key of another webhook, whose own row is gone.</summary>
    Swapped,

    /// <summary>Its key was revoked, then the key's row and the webhook's put back as they were.</summary>
    Revoked,

    /// <summary>The owner paused it; the database says active.</summary>
    Paused,

    /// <summary>The anchor file is lost.</summary>
    LostAnchor,

    /// <summary>The key's scopes hold a NULL.</summary>
    BadScopes,
}
