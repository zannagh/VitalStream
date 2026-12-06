// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// A browser reader's access when <see cref="Outcome"/> is <see cref="BrowserAccessOutcome.Granted"/>: what reads may use,
/// and the signed grant and newest manifest the browser checks it against.
/// </summary>
public sealed record BrowserAccess(BrowserAccessOutcome Outcome, ApiReadAccess? Read = null, byte[]? Grant = null, byte[]? Manifest = null)
{
    public static BrowserAccess Of(BrowserAccessOutcome outcome) => new(outcome);

    public override string ToString() => nameof(BrowserAccess);
}
