// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Devices;

/// <summary>How the first commit of a call fails (<see cref="TakeoverFaults"/>).</summary>
public enum CommitFault
{
    None,

    /// <summary>It throws and nothing is committed.</summary>
    Before,

    /// <summary>It throws, nothing is committed, and the database cannot be asked about it afterwards.</summary>
    Unanswered,

    /// <summary>It is committed, but throws: the answer was lost.</summary>
    After,

    /// <summary>It is committed and nothing the call does afterwards reaches the database: the server stopped there.</summary>
    Crash,
}
