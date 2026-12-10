// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Configuration;

namespace VitalStream.Web.Identity;

/// <summary>What anyone may know about this instance before having an account.</summary>
/// <param name="V">The version of this answer's format.</param>
/// <param name="SignUp">Whether an account needs an invite code.</param>
/// <param name="Claimable">Whether nobody owns the instance yet. Claiming it still takes the setup token.</param>
/// <param name="Source">Where the server's source code is, for running one's own.</param>
/// <param name="MinApp">The oldest app version that works with this server.</param>
public sealed record InstanceView(int V, SignUpMode SignUp, bool Claimable, string Source, string MinApp);
