// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.CredentialGrants;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Export;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Push;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Authentication.Webhooks;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;

namespace VitalStream.Authentication;

/// <summary>Registers sessions, passkeys and account creation.</summary>
public static class AuthenticationSetup
{
    /// <summary>
    /// Adds the services. The signed-in user of a request (<see cref="RequestUser"/>) replaces the anonymous
    /// <see cref="ICurrentUser"/>, so every database context follows the session.
    /// </summary>
    public static IServiceCollection AddVitalStreamAuthentication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddVitalStreamKeys();
        services.AddScoped<RequestUser>();
        services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(provider => provider.GetRequiredService<RequestUser>()));
        services.AddScoped<SessionStore>();
        services.AddHostedService<ExpiredRowPurge>();

        services.AddSingleton<SpentCeremonies>();
        services.AddSingleton(provider => new CeremonySealer(
            new EphemeralDataProtectionProvider().CreateProtector(CeremonySealer.Purpose),
            provider.GetRequiredService<SpentCeremonies>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IFido2>(provider => CreateFido2(provider.GetRequiredService<IOptions<PasskeyOptions>>().Value));
        services.AddSingleton<PasskeyIntegrity>();
        services.AddSingleton<RowTagUpgrade>();
        services.AddHostedService(provider => provider.GetRequiredService<RowTagUpgrade>());
        services.AddScoped<PasskeyCeremonies>();

        services.AddScoped<AccountCreator>();
        services.AddOptions<PhoneSetupOptions>().BindConfiguration(PhoneSetupOptions.SectionName);
        services.AddScoped<SingleUseCodes>();
        services.AddScoped<PhoneSetupCodes>();
        services.AddScoped<PhoneSetupEnrollment>();
        services.AddScoped<PhoneSetupCompletion>();
        services.AddScoped<SetupPhonePromotion>();
        services.AddScoped<Invites>();
        services.AddScoped<SetupTokens>();
        services.AddOptions<SetupOptions>().BindConfiguration(SetupOptions.SectionName);
        services.AddHostedService<SetupTokenIssuer>();

        services.AddSingleton<PassphraseOffers>();
        services.AddSingleton<PendingSetups>();
        services.AddSingleton<PendingRotations>();
        services.AddScoped<AccountSetupWriter>();

        services.AddScoped<PairingCodes>();
        services.AddSingleton<DeviceTokenKeys>();
        services.AddSingleton<TokenHashes>();
        services.AddSingleton<OneTimeTokenIntegrity>();
        services.AddSingleton<SessionIntegrity>();
        services.AddSingleton<DeviceGrants>();
        services.AddSingleton<HeldUnpairings>();
        services.AddSingleton<DeviceGrantSweep>();
        services.AddHostedService(provider => provider.GetRequiredService<DeviceGrantSweep>());
        services.AddScoped<DeviceEnrollment>();
        services.AddScoped<DeviceUnpairing>();
        services.AddScoped<DeviceAuthenticator>();
        services.AddScoped<DeviceConfirmation>();
        services.AddScoped<BatchUploads>();
        services.AddScoped<PhoneHistory>();
        services.AddScoped<UploadBudget>();
        services.AddOptions<UploadLimits>().BindConfiguration(UploadLimits.SectionName);
        services.AddScoped<DeviceDeletes>();
        services.AddScoped<OwnerDeletes>();
        services.AddScoped<VitalStream.Authentication.Context.ContextData>();
        services.AddScoped<SampleBrowser>();
        services.AddScoped<RoutesGroup>();
        services.TryAddSingleton<SampleRangeLimits>();
        services.AddScoped<SampleRangeReader>();
        services.AddHostedService<DeletedSamplePurge>();

        services.AddSingleton<CredentialIntegrity>();
        services.AddSingleton<CredentialGuard>();
        services.AddScoped<CredentialIssuer>();
        services.AddScoped<PhoneCredentialIssuer>();
        services.AddScoped<CredentialRevocation>();
        services.AddScoped<CredentialRewraps>();
        services.AddSingleton<UnreadableKeyLog>();
        services.AddScoped<CredentialAuthenticator>();
        services.AddScoped<CredentialUsage>();
        services.AddScoped<CredentialKeyring>();
        services.AddSingleton<WebhookIntegrity>();
        services.AddSingleton<WebhookGate>();
        services.AddScoped<WebhookIssuer>();
        services.AddScoped<WebhookLifecycle>();
        services.AddScoped<WebhookManualDeliveries>();
        services.AddScoped<WebhookResults>();
        services.AddScoped<WebhookDispatcher>();
        services.AddSingleton<IWebhookSender, WebhookSender>();
        services.AddOptions<WebhookOptions>().BindConfiguration(WebhookOptions.SectionName)
            .Validate(o => o.IsValid(), "VitalStream:Webhooks:AllowedPorts must be ports and BlockedNetworks must be CIDR networks.")
            .ValidateOnStart();
        services.AddSingleton<WebhookWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<WebhookWorker>());
        services.AddScoped<WebhookDeletion>();
        services.AddVitalStreamApple();
        services.AddVitalStreamPush();
        services.AddSingleton<ApiCursors>();
        services.AddScoped<ApiSampleReader>();
        services.AddScoped<SampleCatalog>();
        services.AddSingleton<WriteGrants>();
        services.AddSingleton<WriteGrantSweep>();
        services.AddHostedService(provider => provider.GetRequiredService<WriteGrantSweep>());
        services.AddSingleton<WriteSigning>();
        services.AddSingleton<WriteRequestMac>();
        services.AddScoped<WriteQueue>();
        services.AddScoped<ClientWriteCheck>();
        services.AddScoped<WriteBudget>();
        services.AddScoped<WriteLeases>();
        services.AddScoped<ConsumerMutes>();
        services.AddHostedService<WriteQueueSweeper>();
        return services;
    }

    /// <summary>
    /// The instance keys and the Argon2id queue. The key file and memory locking are checked with the other settings at
    /// start, so a host without them stops before it serves anything.
    /// </summary>
    private static void AddVitalStreamKeys(this IServiceCollection services)
    {
        services.AddOptions<InstanceKeyOptions>().BindConfiguration(InstanceKeyOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<InstanceKeyOptions>, InstanceKeysValidation>();
        services.AddSingleton(provider => InstanceKeys.Load(provider.GetRequiredService<IOptions<InstanceKeyOptions>>().Value.File));
        services.AddHostedService<KeyFileWarnings>();
        services.TryAddSingleton(_ => new KdfPolicy());
        services.AddSingleton(_ => new KdfQueue());
        services.AddSingleton<KeyVault>();
        services.AddSingleton<ManifestAnchors>();
        services.AddHostedService<AnchorFileCheck>();
        services.AddHostedService<KeyVaultSweeper>();
        services.AddScoped<PassphraseUnlock>();
        services.AddScoped<PassphraseChange>();
        services.AddScoped<KeyManifestUpdates>();
        services.AddScoped<RotationWriter>();
        services.AddScoped<PhoneManifestIntake>();
        services.AddSingleton<PendingPhoneMoves>();
        services.AddScoped<PhoneMoveStart>();
        services.AddScoped<PhoneMoveHandoff>();
        services.AddScoped<PhoneMoveSwitch>();
        services.AddScoped<PhoneMoveTestRead>();
        services.AddScoped<PhoneMoveHead>();
        services.AddScoped<BrowserReaderRequests>();
        services.AddScoped<BrowserGrantIntake>();
        services.AddScoped<CredentialGrantIntake>();
        services.AddScoped<CredentialGrantAccess>();
        services.AddScoped<CredentialGrantList>();
        services.AddScoped<RecoveryDevices>();
        services.AddScoped<RecoveryDeviceCodes>();
        services.AddScoped<RecoverySeals>();
        services.AddScoped<PhoneKeysFreeze>();
        services.AddScoped<PhoneRecoveries>();
        services.AddScoped<PhoneRecoveryControls>();
        services.AddScoped<PhoneKitRenewals>();
        services.AddScoped<PendingKitRenewals>();
        services.AddScoped<PasskeyManagement>();
        services.AddSingleton<PhoneHandoffs>();
        services.AddScoped<PhoneSuccessors>();
        services.AddScoped<RecoveryCarryOut>();
        services.AddSingleton<RecoveryWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<RecoveryWorker>());
        services.AddScoped<BrowserReaderGrants>();
        services.AddScoped<BrowserReaderAccess>();
        services.AddScoped<PhoneKeyedAccount>();
        services.AddScoped<KeyRotations>();
        services.AddScoped<AccountReset>();
        services.AddScoped<AccountDeletion>();
        services.AddOptions<ExportOptions>().BindConfiguration(ExportOptions.SectionName);
        services.AddSingleton<ExportSlots>();
        services.AddScoped<AccountExport>();
        services.AddHostedService<ResetWorker>();
        services.AddHostedService<DeletionWorker>();
        services.AddHostedService<UnfinishedAccountSweeper>();
        services.AddHostedService<ServerKeyedAccountCount>();
    }

    // RP id = host of the public origin, and that origin is the only one accepted. Without an origin, nothing verifies.
    private static Fido2 CreateFido2(PasskeyOptions options)
    {
        var origin = options.Origin is null ? null : new Uri(options.Origin);
        return new Fido2(new Fido2Configuration
        {
            RPID = origin?.Host ?? "invalid",
            RPName = "VitalStream",
            Origins = origin is null ? new HashSet<string>() : new HashSet<string>(StringComparer.Ordinal) { options.Origin! },
            Timeout = (uint)CeremonySealer.Lifetime.TotalMilliseconds,
        });
    }
}
