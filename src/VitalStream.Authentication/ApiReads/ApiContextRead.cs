// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// A read of one group's samples or of one sample: the value, or <see cref="ContextOff"/> when it is of a context group
/// (location, device) and the account's context switch is not on, so nothing of it is given out.
/// </summary>
/// <typeparam name="T">What the read gives when it is allowed.</typeparam>
public sealed record ApiContextRead<T>(T? Value, bool ContextOff)
    where T : class
{
    public override string ToString() => nameof(ApiContextRead<T>);
}
