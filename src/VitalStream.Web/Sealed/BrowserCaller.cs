// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;

namespace VitalStream.Web.Sealed;

/// <summary>The browser reader a sealed read authorized as; set once by <see cref="BrowserGrantFilter"/>.</summary>
public sealed class BrowserCaller
{
    private BrowserAccess? access;

    public BrowserAccess Access => access ?? throw new InvalidOperationException("The request has no browser grant.");

    public void Set(BrowserAccess granted)
    {
        ArgumentNullException.ThrowIfNull(granted);
        if (access is not null || granted.Outcome != BrowserAccessOutcome.Granted)
        {
            throw new InvalidOperationException("The request already has a browser grant, or this one is not in force.");
        }

        access = granted;
    }

    public override string ToString() => nameof(BrowserCaller);
}
