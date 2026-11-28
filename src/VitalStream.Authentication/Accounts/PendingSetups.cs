// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>Account setups waiting for their recovery code to be confirmed (see <see cref="PendingKeys{T}"/>).</summary>
public sealed class PendingSetups(TimeProvider time) : PendingKeys<PreparedSetup>(time)
{
    /// <summary>How fresh the passkey sign-in of a session must be to start setup or recovery.</summary>
    public static readonly TimeSpan RecentSignIn = TimeSpan.FromMinutes(10);
}
