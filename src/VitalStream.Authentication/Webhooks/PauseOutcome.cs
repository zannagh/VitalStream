// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public enum PauseOutcome
{
    Done,

    NotFound,

    /// <summary>It does not run again: its rows are not to be believed, or the owner paused it and a management key asked.</summary>
    Refused,
}
