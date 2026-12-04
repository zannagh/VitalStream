// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Browsing;

/// <summary>Reading samples back in an unlocked session. All payloads are made up.</summary>
[Trait("Db", "Postgres")]
public sealed class SampleBrowserTests
{
    [PostgresFact]
    public async Task ALockedSession_ReadsNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadSyntheticAsync(host, userId, phone, 1);

        var (types, samples) = await ReadAsync(host, userId, Guid.NewGuid());

        Assert.Null(types);
        Assert.Null(samples);
    }

    [PostgresFact]
    public async Task TheNewestStart_TellsLockedFromEmpty()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadSyntheticAsync(host, userId, phone, 3);
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var browser = scope.ServiceProvider.GetRequiredService<SampleBrowser>();
        var session = Session(host, userId);

        Task<NewestSample?> NewestAsync(Guid sessionId, string type, long beforeUs) =>
            browser.NewestStartAsync(userId, sessionId, type, beforeUs, CancellationToken.None);

        Assert.Null(await NewestAsync(Guid.NewGuid(), SyntheticBatch.StepType, long.MaxValue));
        Assert.Equal(new NewestSample(null), await NewestAsync(session, "Unknown", long.MaxValue));
        Assert.Equal(new NewestSample(2_000_000), await NewestAsync(session, SyntheticBatch.StepType, long.MaxValue));
        Assert.Equal(new NewestSample(1_000_000), await NewestAsync(session, SyntheticBatch.StepType, 2_000_000));
    }

    [PostgresFact]
    public async Task AnUnlockedSession_ReadsInTimeOrder_AlsoAfterARotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadSyntheticAsync(host, userId, phone, 3);
        using var rotated = await browser.PostAsync("/account/groups/activity/rotate");
        rotated.EnsureSuccessStatusCode();

        var (types, samples) = await ReadAsync(host, userId, Session(host, userId));

        var type = Assert.Single(types!);
        Assert.Equal((SyntheticBatch.StepType, 3, 0L, 2_000_000L), (type.Type, type.Count, type.FirstStartUs, type.LastStartUs));
        Assert.Equal(host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), type.LastUploadedAt.ToUnixTimeMilliseconds());
        Assert.Equal(["synthetic0", "synthetic1", "synthetic2"], samples!.Samples.Select(s => s.Payload));
        Assert.False(samples.MoreExist);
    }

    [PostgresFact]
    public async Task OnlyTheNewestRowsAreRead_AndLongPayloadsAreShortened()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var filler = new string('x', SampleBrowser.MaxPayloadChars);
        await UploadSyntheticAsync(host, userId, phone, SampleBrowser.MaxRows + 1, i => filler + i);

        var (_, samples) = await ReadAsync(host, userId, Session(host, userId));

        Assert.True(samples!.MoreExist);
        Assert.Equal(SampleBrowser.MaxRows, samples.Samples.Count);
        Assert.Equal(1_000_000, samples.Samples[0].StartUs);
        Assert.All(samples.Samples, s => Assert.True(s.Shortened && s.Payload!.Length == SampleBrowser.MaxPayloadChars));
    }

    [PostgresFact]
    public async Task ATamperedRowIsUnreadable_AndADeletedOneIsGone()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadSyntheticAsync(host, userId, phone, 3);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Samples.Where(s => s.StartUs == 0).ExecuteUpdateAsync(u => u.SetProperty(s => s.EndUs, 999));
            var now = host.Clock.GetUtcNow();
            await context.Samples.Where(s => s.StartUs == 1_000_000).ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, now));
        }

        var (types, samples) = await ReadAsync(host, userId, Session(host, userId));

        Assert.Equal(2, Assert.Single(types!).Count);
        Assert.Equal([null, "synthetic2"], samples!.Samples.Select(s => s.Payload));
    }

    [PostgresFact]
    public async Task ALargeCiphertext_StaysInTheDatabase_AndIsShownAsTooLarge()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var large = new string('x', SampleBrowser.MaxCiphertextBytes);
        await UploadSyntheticAsync(host, userId, phone, 2, i => i == 0 ? large : "synthetic");
        await using var context = host.Contexts.For(userId);
        var query = SampleBrowser.Rows(context, userId, new SampleQuery(SyntheticBatch.StepType));

        var rows = await query.ToListAsync();
        var (_, samples) = await ReadAsync(host, userId, Session(host, userId));

        Assert.Contains("CASE", query.ToQueryString(), StringComparison.Ordinal);
        Assert.Contains("length(", query.ToQueryString(), StringComparison.Ordinal);
        Assert.Equal([(false, true), (true, false)], rows.Select(r => (r.TooLarge, r.Ciphertext is not null)));
        Assert.Equal([(true, null), (false, "synthetic")], samples!.Samples.Select(s => (s.TooLarge, s.Payload)));
    }

    [Theory]
    [InlineData("abc", 5, "abc")]
    [InlineData("abc", 2, "ab")]
    [InlineData("a\U0001F600b", 2, "a")]
    [InlineData("a\U0001F600b", 3, "a\U0001F600")]
    [InlineData("\U0001F600", 0, "")]
    public void ShortenedText_NeverEndsInHalfACharacter(string text, int length, string expected) =>
        Assert.Equal(expected, PayloadText.Prefix(text, length));

    private static async Task UploadSyntheticAsync(
        IdentityHost host,
        Guid userId,
        SyntheticPhone phone,
        int count,
        Func<int, string>? payload = null)
    {
        var uuids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids, payload: payload);
        using var owned = dataKey;
        await UploadAsync(phone, batch);
    }

    /// <summary>The one unlocked session of the account.</summary>
    private static Guid Session(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        return Assert.Single(vault.Sessions(), session => vault.IsUnlocked(session, userId));
    }

    private static async Task<(IReadOnlyList<SampleTypeSummary>? Types, DecryptedSamples? Samples)> ReadAsync(
        IdentityHost host,
        Guid userId,
        Guid sessionId)
    {
        var browser = new SampleBrowser(host.Contexts, host.Factory.Services.GetRequiredService<KeyVault>());
        return (
            await browser.TypesAsync(userId, sessionId, CancellationToken.None),
            await browser.ReadAsync(userId, sessionId, new SampleQuery(SyntheticBatch.StepType), CancellationToken.None));
    }
}
