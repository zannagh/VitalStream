// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;

namespace VitalStream.Authentication.Accounts;

/// <summary>Full rotations and recoveries waiting for their new recovery code to be confirmed (see <see cref="PendingKeys{T}"/>).</summary>
public sealed class PendingRotations(TimeProvider time) : PendingKeys<PreparedRotation>(time);
