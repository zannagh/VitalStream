// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>What became of a job handed to the <see cref="KdfQueue"/>.</summary>
public enum KdfQueueStatus
{
    /// <summary>The job ran.</summary>
    Done,

    /// <summary>The account already had a job waiting or running; this one was refused without waiting.</summary>
    AccountBusy,

    /// <summary>No slot came free within the wait budget; the job did not run.</summary>
    TimedOut,
}
