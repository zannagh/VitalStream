// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The second part of the states of <see cref="GuardTableTests"/>.</summary>
[Trait("Db", "Postgres")]
public sealed class GuardTableSecondTests : GuardTableTests
{
    public static TheoryData<GuardState> States => StatesOfPart(1);

    [PostgresTheory]
    [MemberData(nameof(States))]
    public Task EveryOperation_InThisState(GuardState state) => AssertHoldsAsync(state);
}
