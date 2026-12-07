// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSec.Cryptography;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The steps of a move to phone keys as the web page and a synthetic phone take them.</summary>
internal static class PhoneMoveFlows
{
    public const string Start = "/account/phone-move";

    public const string Handoff = "/sync/v1/phone-move/handoff";

    public const string Complete = "/sync/v1/phone-move/complete";
    public const string Head = "/sync/v1/phone-move/head";

    /// <summary>Puts the account on the allowlist of accounts that may move (empty by default: moves are off).</summary>
    public static void AllowMove(IdentityHost host, Guid userId) =>
        host.Factory.Services.GetRequiredService<IOptions<PhoneMoveOptions>>().Value.AllowedAccounts.Add(userId);

    /// <summary>Takes the account off the allowlist again.</summary>
    public static void DisallowMove(IdentityHost host, Guid userId) =>
        host.Factory.Services.GetRequiredService<IOptions<PhoneMoveOptions>>().Value.AllowedAccounts.Remove(userId);

    public static async Task<(Guid MoveId, byte[] Code)> StartAsync(Browser browser)
    {
        using var response = await browser.PostAsync(Start, new { confirm = "move my keys to my phone" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var view = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (view.GetProperty("moveId").GetGuid(), view.GetProperty("code").GetBytesFromBase64());
    }

    public static Task<HttpResponseMessage> HandOffAsync(SyntheticPhone phone, Guid moveId, byte[] code, Key oneTime) =>
        phone.SendAsync(
            HttpMethod.Post,
            Handoff,
            body: new { moveId, code, publicKey = oneTime.PublicKey.Export(KeyBlobFormat.RawPublicKey) });

    /// <summary>Opens the handoff as the phone does, bound to the account, the move and the last server manifest.</summary>
    public static (byte[] Seed, List<(string Group, long Epoch, byte[] Key)> Groups) Open(
        JsonElement handoff, Key oneTime, Guid userId, Guid moveId, byte[] oldManifest, long oldCounter)
    {
        var info = new KeyHandoffContext(userId, moveId, oldCounter, SHA256.HashData(oldManifest)).ToHpkeInfo();
        var ciphertext = handoff.GetProperty("ciphertext").GetBytesFromBase64();
        var plain = new byte[ciphertext.Length - Vs1Hpke.TagSize];
        Vs1Hpke.Open(oneTime, handoff.GetProperty("enc").GetBytesFromBase64(), info, [], ciphertext, plain);
        var reader = new CanonicalReader(plain);
        var seed = reader.ReadField(32).ToArray();
        var list = new CanonicalReader(reader.ReadField());
        var groups = new List<(string, long, byte[])>();
        while (!list.AtEnd)
        {
            groups.Add((System.Text.Encoding.UTF8.GetString(list.ReadField()), list.ReadInt64(), list.ReadField(32).ToArray()));
        }

        return (seed, groups);
    }

    /// <summary>The change 2 after <paramref name="oldManifest"/>, cross-signed by the old identity key, and its seals.</summary>
    public static object Change2(Guid moveId, Guid userId, byte[] oldManifest, byte[] oldSeed, Guid phoneId, long atMs) =>
        SignedChange2(moveId, userId, oldManifest, oldSeed, phoneId, atMs).Body;

    /// <summary>As <see cref="Change2"/>, with what the phone keeps: the signed manifest, its content and the new identity key's seed.</summary>
    public static MovedChange2 SignedChange2(Guid moveId, Guid userId, byte[] oldManifest, byte[] oldSeed, Guid phoneId, long atMs)
    {
        var old = ManifestSigner.Decode(oldManifest);
        var identitySeed = RandomNumberGenerator.GetBytes(32);
        var uploadSeed = RandomNumberGenerator.GetBytes(32);
        using var identity = SigningKeys.FromSeed(identitySeed);
        using var upload = SigningKeys.FromSeed(uploadSeed);
        using var previous = SigningKeys.FromSeed(oldSeed);
        var groups = old.Groups.Select(g => new ManifestGroupKey(g.Group, g.GroupEpoch + 1, NewX25519())).ToList();
        var manifest = new PhoneManifest(
            userId, old.KeyEpoch + 1, old.Counter + 1, atMs, SHA256.HashData(oldManifest), KeyChange.Handover,
            SigningKeys.PublicKeyBytes(identity), [], [], phoneId,
            [new ManifestPhone(phoneId, NewX25519(), SigningKeys.PublicKeyBytes(upload))], groups, []);
        var signed = PhoneManifestSigner.Sign(manifest, identity, previous);
        var seals = groups.Select(g => Seal(g.Group, g.GroupEpoch, g.PublicKey))
            .Prepend(Seal("identity", 0, SigningKeys.PublicKeyBytes(identity)))
            .ToList();
        var recoveryCode = RandomNumberGenerator.GetBytes(RecoveryVerifier.CodeSize);
        var recoveryId = Guid.NewGuid();
        var recovery = new
        {
            recoveryId,
            @sealed = RandomNumberGenerator.GetBytes(80),
            verifier = RecoveryVerifier.Derive(recoveryCode, userId, recoveryId),
        };
        return new MovedChange2(new { moveId, manifest = signed, seals, recovery }, signed, manifest, identitySeed, uploadSeed, recoveryCode, recoveryId);
    }

    public static async Task<(byte[] Manifest, long Counter)> ServerManifestAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        return (user.Manifest!, user.ManifestCounter);
    }

    public static async Task AssertRefusedAsync(HttpResponseMessage response, string reason)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }
    }

    public static Task AddLocationRowAsync(IdentityHost host, Guid userId, Guid deviceId) =>
        AddRowAsync(host, userId, deviceId, TypeGroup.Location);

    /// <summary>One stored record of <paramref name="group"/> at group epoch 1, with made-up bytes; its id.</summary>
    public static async Task<Guid> AddRowAsync(IdentityHost host, Guid userId, Guid deviceId, TypeGroup group)
    {
        var dataKey = new DataKey
        {
            Id = Guid.NewGuid(), UserId = userId, Group = group, GroupEpoch = 1,
            HpkeEnc = RandomNumberGenerator.GetBytes(32), WrappedDek = RandomNumberGenerator.GetBytes(48),
            CommitTag = RandomNumberGenerator.GetBytes(32),
        };
        var uuid = Guid.NewGuid();
        await using var context = host.Contexts.For(userId);
        context.DataKeys.Add(dataKey);
        context.Samples.Add(new Sample
        {
            UserId = userId, Uuid = uuid, Type = "Synthetic", Group = group, StartUs = 1000,
            EndUs = 2000, SourceId = Guid.NewGuid(), PayloadVersion = 1, DataKeyId = dataKey.Id,
            Nonce = RandomNumberGenerator.GetBytes(24), Ciphertext = RandomNumberGenerator.GetBytes(32),
            UploadedByDevice = deviceId, UploadedAt = host.Clock.GetUtcNow(),
        });
        await context.SaveChangesAsync();
        return uuid;
    }

    public static object Seal(string target, long groupEpoch, byte[] publicKey) =>
        new { target, groupEpoch, publicKey, @sealed = RandomNumberGenerator.GetBytes(80) };

    public static byte[] NewX25519()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }
}
