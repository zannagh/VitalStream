// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Tests;

/// <summary>
/// One account with exactly one row in every table. Everything is made up; the "encrypted" fields are random bytes.
/// </summary>
public sealed class SyntheticAccount
{
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public SyntheticAccount(Guid? sampleUuid = null)
    {
        var id = Guid.NewGuid();
        User = new User { Id = id, Name = "synthetic", CreatedAt = Now };
        GroupKey = new GroupKey { UserId = id, Group = TypeGroup.Activity, PublicKey = Bytes(), WrappedPrivateKey = Bytes() };
        Credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = id, Name = "synthetic consumer", Verifier = Bytes(),
            Scopes = ["read:activity"], CreatedAt = Now, ExpiresAt = Now.AddDays(90),
        };
        Device = new Device
        {
            Id = Guid.NewGuid(), UserId = id, Model = "TestPhone", OsVersion = "0.0", PublicKey = Bytes(),
            TokenHash = Bytes(), CreatedAt = Now, ExpiresAt = Now.AddDays(30),
        };
        DataKey = new DataKey
        {
            Id = Guid.NewGuid(), UserId = id, Group = TypeGroup.Activity,
            HpkeEnc = Bytes(), WrappedDek = Bytes(), CommitTag = Bytes(),
        };
        Sample = NewSample(sampleUuid ?? Guid.NewGuid());
    }

    public User User { get; }

    public GroupKey GroupKey { get; }

    public ApiCredential Credential { get; }

    public Device Device { get; }

    public DataKey DataKey { get; }

    public Sample Sample { get; }

    public static byte[] Bytes() => RandomNumberGenerator.GetBytes(32);

    public Sample NewSample(Guid uuid) => new()
    {
        UserId = User.Id, Uuid = uuid, Type = "SyntheticType", Group = DataKey.Group, StartUs = 1000, EndUs = 2000, SourceId = Guid.NewGuid(),
        PayloadVersion = 1, DataKeyId = DataKey.Id, Nonce = Bytes(), Ciphertext = Bytes(),
        UploadedByDevice = Device.Id, UploadedAt = Now,
    };

    public async Task SaveAsync(PostgresTestDatabase database)
    {
        await using var context = database.CreateContext(User.Id);
        context.AddRange(User, GroupKey, Credential, Device, DataKey, Sample);
        context.AddRange(NewKeyWrap(), NewPasskey(), NewToken(), NewBatch(), NewWrite(), NewPendingDelete(), NewSession());
        context.AddRange(NewNotice(), NewAppleAccount(), NewPhoneManifest(), NewPhoneKeySeal());
        var webhook = NewWebhook();
        context.AddRange(webhook, NewDelivery(webhook.Id), NewUsage());
        var grant = NewBrowserGrant();
        context.AddRange(grant, NewBrowserGrantWrap(grant.Id), NewBrowserReaderRequest());
        var credentialGrant = NewCredentialGrant();
        context.AddRange(credentialGrant, NewCredentialGrantWrap(credentialGrant.Id));
        context.Add(new PhoneRecoveryRow { UserId = User.Id, DeviceId = Device.Id, ManifestHash = Bytes(), Request = Bytes(), RequestedAt = Now });
        context.Add(new PhoneKitRenewalRow { UserId = User.Id, DeviceId = Device.Id, ManifestHash = Bytes(), Request = Bytes(), RequestedAt = Now });
        context.Add(new HistoryRetirement
        {
            Id = Guid.NewGuid(), UserId = User.Id, Group = TypeGroup.Activity, GroupEpoch = 2, KeyEpoch = 2, Retired = 1, HighWaterSeq = 1,
            DeviceId = Device.Id, RetiredAt = Now,
        });
        await context.SaveChangesAsync();
    }

    private KeyWrap NewKeyWrap() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, Kind = KeyWrapKind.Credential, Group = TypeGroup.Activity, GroupEpoch = 0,
        CredentialId = Credential.Id, Kdf = "{}", Nonce = Bytes(), Ciphertext = Bytes(),
    };

    private Passkey NewPasskey() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, CredentialId = Bytes(), PublicKey = Bytes(), CreatedAt = Now,
    };

    private OneTimeToken NewToken() => new()
    {
        IdHash = Bytes(), Purpose = TokenPurpose.Pairing, UserId = User.Id, ExpiresAt = Now.AddMinutes(10),
    };

    private Session NewSession() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, IdHash = Bytes(), CreatedAt = Now, LastSeenAt = Now, ExpiresAt = Now.AddHours(12),
    };

    private Webhook NewWebhook() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, CredentialId = Credential.Id, Url = "https://hooks.example.test/in",
        SealedSigningKey = Bytes(), CreatedAt = Now,
    };

    private WebhookUsage NewUsage() => new() { UserId = User.Id, WindowStart = Now, Used = 1 };

    private WebhookDelivery NewDelivery(Guid webhookId) => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, WebhookId = webhookId, CreatedAt = Now,
    };

    private Notice NewNotice() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, Kind = NoticeKind.GroupRotated, Group = TypeGroup.Activity, CreatedAt = Now,
    };

    private PhoneManifestRow NewPhoneManifest() => new()
    {
        UserId = User.Id, Counter = 1, Signed = Bytes(), Hash = Bytes(), ReceivedAt = Now,
    };

    private PhoneKeySealRow NewPhoneKeySeal() => new()
    {
        UserId = User.Id, Id = Guid.NewGuid(), KeyEpoch = 2, Target = "identity", PublicKey = Bytes(), Sealed = Bytes(),
    };

    private BrowserGrantRow NewBrowserGrant() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, RequestId = Guid.NewGuid(), Signed = Bytes(), Groups = ["activity"], CreatedAt = Now,
        ExpiresAt = Now.AddDays(30),
    };

    private BrowserGrantWrap NewBrowserGrantWrap(Guid grantId) => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, GrantId = grantId, Group = TypeGroup.Activity, GroupEpoch = 1, Enc = Bytes(), Ciphertext = Bytes(),
    };

    private CredentialGrantRow NewCredentialGrant() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, CredentialId = Credential.Id, Signed = Bytes(), KeyEpoch = 2, ApprovedAt = Now,
        ExpiresAt = Now.AddDays(90),
    };

    private CredentialGrantWrap NewCredentialGrantWrap(Guid grantId) => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, GrantId = grantId, Group = TypeGroup.Activity, GroupEpoch = 2, Enc = Bytes(), Ciphertext = Bytes(),
    };

    private BrowserReaderRequest NewBrowserReaderRequest() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, PublicKey = Bytes(), SecretHash = Bytes(), CreatedAt = Now, ExpiresAt = Now.AddMinutes(15),
    };

    private AppleAccount NewAppleAccount() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, Subject = "000000.synthetic." + Guid.NewGuid().ToString("N"), LinkedAt = Now,
    };

    private UploadBatch NewBatch() => new()
    {
        DeviceId = Device.Id, BatchId = Guid.NewGuid(), UserId = User.Id, ContentHash = Bytes(),
        ResultCounts = "{}", CreatedAt = Now,
    };

    private QueuedWrite NewWrite() => new()
    {
        Id = Guid.NewGuid(), UserId = User.Id, DeviceId = Device.Id, CredentialId = Credential.Id,
        IdempotencyKey = "synthetic-key", Type = "SyntheticType", HpkeEnc = Bytes(), PayloadCiphertext = Bytes(),
        PayloadHash = Bytes(), Signature = Bytes(), CreatedAt = Now, ExpiresAt = Now.AddDays(14),
    };

    private PendingDelete NewPendingDelete() => new()
    {
        DeviceId = Device.Id, SampleUuid = Sample.Uuid, UserId = User.Id, RequestedAt = Now,
    };
}
