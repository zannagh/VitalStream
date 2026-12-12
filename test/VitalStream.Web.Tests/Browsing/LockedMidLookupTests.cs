// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Browsing;

/// <summary>A session that locks while a lookup is running gets nothing of it. All payloads are made up.</summary>
[Trait("Db", "Postgres")]
public sealed class LockedMidLookupTests
{
    private const string Unit = "vs-canary-unit";

    [PostgresTheory]
    [InlineData("newest")]
    [InlineData("samples")]
    [InlineData("units")]
    public async Task TheBrowser_AnswersLocked_NotEmptyAndNotWhatItRead(string lookup)
    {
        var interceptor = new LockMidLookup();
        await using var host = IdentityHost.Start(interceptor.Register);
        var (userId, _, phone) = await PairedAsync(host);
        await UploadStepsAsync(host, userId, phone);
        var (vault, session) = Session(host, userId);
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var browser = scope.ServiceProvider.GetRequiredService<SampleBrowser>();
        interceptor.Arm(1, () => vault.Lock(session));

        object? answer = lookup switch
        {
            "newest" => await browser.NewestStartAsync(userId, session, SyntheticBatch.StepType, long.MaxValue, CancellationToken.None),
            "samples" => await browser.ReadAsync(userId, session, new SampleQuery(SyntheticBatch.StepType), CancellationToken.None),
            _ => await browser.NewestOfEachAsync(userId, session, [SyntheticBatch.StepType], CancellationToken.None),
        };

        Assert.True(interceptor.Ran);
        Assert.Null(answer);
    }

    private static (KeyVault Vault, Guid Session) Session(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        return (vault, Assert.Single(vault.Sessions(), session => vault.IsUnlocked(session, userId)));
    }

    private static async Task UploadStepsAsync(IdentityHost host, Guid userId, SyntheticPhone phone)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, [Guid.NewGuid()], payload: _ => $$"""{"value":1,"unit":"{{Unit}}"}""");
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }
}
