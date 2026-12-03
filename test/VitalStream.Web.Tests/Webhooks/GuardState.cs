// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>What someone who can write the database, or a lost anchor file, can make of a webhook.</summary>
public enum GuardState
{
    /// <summary>Nothing wrong; the control.</summary>
    Healthy,

    /// <summary>Deleted as leaked by the owner, then every row put back.</summary>
    PutBack,

    /// <summary>The webhook's row points at the key it had before its last new secret.</summary>
    Swapped,

    /// <summary>It got a new secret for more groups; that key's row is hidden, and the older key's and webhook's rows are put back.</summary>
    FewerGroups,

    /// <summary>Its key was revoked, then the key's row and the webhook's put back as they were.</summary>
    Revoked,

    /// <summary>Its public key came from a management key revoked as leaked while the rows were hidden.</summary>
    Leaked,

    /// <summary>The owner paused it; the database says active.</summary>
    Paused,

    /// <summary>The anchor file is lost.</summary>
    LostAnchor,

    /// <summary>The key's scopes hold a NULL.</summary>
    BadScopes,
}
