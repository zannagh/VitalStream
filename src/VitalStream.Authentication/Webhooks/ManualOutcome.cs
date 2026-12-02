// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public enum ManualOutcome
{
    Queued,

    NotFound,

    /// <summary>The webhook is paused or stopped.</summary>
    NotActive,

    /// <summary>The account asked for too many within a minute.</summary>
    TooMany,
}
