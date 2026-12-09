// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data;

/// <content>The per-user global query filters. Every entity must be listed here.</content>
public partial class VitalStreamDbContext
{
    private void ApplyOwnership(ModelBuilder model)
    {
        // The explicit null check matters: without it, a null user would match rows whose owner is null.
        model.Entity<User>().OwnedBy(nameof(User.Id), e => CurrentUserId != null && e.Id == CurrentUserId);
        model.Entity<PhoneManifestRow>().OwnedBy(nameof(PhoneManifestRow.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<PhoneKeySealRow>().OwnedBy(
            nameof(PhoneKeySealRow.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<GroupKey>().OwnedBy(nameof(GroupKey.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<KeyWrap>().OwnedBy(nameof(KeyWrap.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<Passkey>().OwnedBy(nameof(Passkey.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<OneTimeToken>().OwnedBy(
            nameof(OneTimeToken.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<Device>().OwnedBy(nameof(Device.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<ApiCredential>().OwnedBy(
            nameof(ApiCredential.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<DataKey>().OwnedBy(nameof(DataKey.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<Sample>().OwnedBy(nameof(Sample.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<UploadBatch>().OwnedBy(
            nameof(UploadBatch.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<QueuedWrite>().OwnedBy(
            nameof(QueuedWrite.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<PendingDelete>().OwnedBy(
            nameof(PendingDelete.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<UploadDay>().OwnedBy(nameof(UploadDay.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<Session>().OwnedBy(nameof(Session.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<Notice>().OwnedBy(nameof(Notice.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<Webhook>().OwnedBy(nameof(Webhook.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<WebhookDelivery>().OwnedBy(
            nameof(WebhookDelivery.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<WebhookUsage>().OwnedBy(nameof(WebhookUsage.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<AppleAccount>().OwnedBy(
            nameof(AppleAccount.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<BrowserReaderRequest>().OwnedBy(
            nameof(BrowserReaderRequest.UserId),
            e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<BrowserGrantRow>().OwnedBy(nameof(BrowserGrantRow.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<CredentialGrantRow>().OwnedBy(nameof(CredentialGrantRow.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<CredentialGrantWrap>().OwnedBy(nameof(CredentialGrantWrap.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<PhoneRecoveryRow>().OwnedBy(nameof(PhoneRecoveryRow.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<PhoneKitRenewalRow>().OwnedBy(nameof(PhoneKitRenewalRow.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<HistoryRetirement>().OwnedBy(nameof(HistoryRetirement.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
        model.Entity<BrowserGrantWrap>().OwnedBy(nameof(BrowserGrantWrap.UserId), e => CurrentUserId != null && e.UserId == CurrentUserId);
    }
}
