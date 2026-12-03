// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public enum PauseOutcome
{
    Done,

    NotFound,

    /// <summary>The webhook's rows are not to be believed, so it does not run again.</summary>
    Refused,
}
