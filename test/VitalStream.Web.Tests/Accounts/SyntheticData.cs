// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>One synthetic row in every table a reset clears, for an account whose activity group key epoch 1 exists.</summary>
internal static class SyntheticData
{
    public static async Task AddAsync(BoundContextFactory contexts, Guid userId, Guid sampleUuid)
    {
        var now = DateTimeOffset.UtcNow;
        var device = new Device
        {
            Id = Guid.NewGuid(), UserId = userId, Model = "Synthetic", OsVersion = "0", PublicKey = Bytes(), TokenHash = Bytes(),
            CreatedAt = now, ExpiresAt = now.AddDays(30),
        };
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = userId, Name = "Synthetic", Verifier = Bytes(), Scopes = ["read:activity"],
            CreatedAt = now, ExpiresAt = now.AddDays(90),
        };
        var dataKey = new DataKey
        {
            Id = Guid.NewGuid(), UserId = userId, Group = TypeGroup.Activity, GroupEpoch = 1, HpkeEnc = Bytes(), WrappedDek = Bytes(), CommitTag = Bytes(),
        };
        await using var context = contexts.For(userId);
        context.AddRange(device, credential, dataKey);
        context.Add(new Sample
        {
            UserId = userId, Uuid = sampleUuid, Type = "SyntheticType", Group = TypeGroup.Activity, StartUs = 1000, EndUs = 2000,
            SourceId = Guid.NewGuid(), PayloadVersion = 1, DataKeyId = dataKey.Id, Nonce = Bytes(), Ciphertext = Bytes(),
            UploadedByDevice = device.Id, UploadedAt = now,
        });
        context.Add(new UploadBatch { DeviceId = device.Id, BatchId = Guid.NewGuid(), UserId = userId, ContentHash = Bytes(), ResultCounts = "{}", CreatedAt = now });
        context.Add(new QueuedWrite
        {
            Id = Guid.NewGuid(), UserId = userId, DeviceId = device.Id, CredentialId = credential.Id, IdempotencyKey = "synthetic",
            Type = "SyntheticType", HpkeEnc = Bytes(), PayloadCiphertext = Bytes(), PayloadHash = Bytes(), Signature = Bytes(),
            CreatedAt = now, ExpiresAt = now.AddDays(14),
        });
        context.Add(new PendingDelete { DeviceId = device.Id, SampleUuid = sampleUuid, UserId = userId, RequestedAt = now });
        context.Add(new OneTimeToken { IdHash = Bytes(), Purpose = TokenPurpose.Pairing, UserId = userId, ExpiresAt = now.AddMinutes(10) });
        await context.SaveChangesAsync();
    }

    private static byte[] Bytes() => RandomNumberGenerator.GetBytes(32);
}
