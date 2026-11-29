// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>The new wraps of a group rotation, and the credentials it skipped because their key material did not open.</summary>
internal sealed class RewrapResult
{
    public List<KeyWrap> Wraps { get; } = [];

    public List<Guid> Skipped { get; } = [];
}
