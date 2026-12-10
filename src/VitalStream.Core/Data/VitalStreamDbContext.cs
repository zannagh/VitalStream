// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data;

/// <summary>
/// The VitalStream database. Each context is bound to the user who was signed in when it was created: queries return only
/// that user's rows and saves can only change them. Code that must look across users before anyone is signed in (finding a
/// credential or token by its hash) says so with <c>IgnoreQueryFilters()</c>.
/// </summary>
/// <remarks>
/// <para>
/// Jobs that work across users, such as purges, use bulk <c>ExecuteDelete</c> or <c>ExecuteUpdate</c> on a query with
/// <c>IgnoreQueryFilters()</c>, or an explicit system context if one is added. They must not load other users' rows and call
/// <c>SaveChanges</c>: the save guard refuses that.
/// </para>
/// <para>
/// Such a job handles one user per transaction, which includes filtering each bulk statement to one user. The change feed
/// trigger holds a lock per user until commit, so a transaction that changes several users' samples can deadlock.
/// </para>
/// <para>
/// Transient errors, deadlocks among them, are retried. A transaction the caller opens has to run inside
/// <c>Database.CreateExecutionStrategy().ExecuteAsync</c>, which repeats the whole block. The block must therefore be safe
/// to repeat, also after a commit whose reply was lost, and should create its own context for each attempt.
/// </para>
/// <para>
/// The save guard only sees <c>SaveChanges</c>. <c>ExecuteUpdate</c>, <c>ExecuteDelete</c> and <c>ExecuteSql</c> bypass it,
/// and the query filters do not apply to <c>ExecuteSql</c> at all. Database triggers are the backstop against changing a
/// row's owner; nothing in the database stops bulk or raw SQL from reading, changing or deleting another user's rows.
/// </para>
/// </remarks>
public partial class VitalStreamDbContext : DbContext
{
    public VitalStreamDbContext(DbContextOptions<VitalStreamDbContext> options, ICurrentUser currentUser)
        : base(options)
    {
        CurrentUserId = currentUser.UserId;
    }

    /// <summary>Gets the user this context is bound to, or null.</summary>
    public Guid? CurrentUserId { get; }

    public DbSet<User> Users => Set<User>();

    public DbSet<PhoneManifestRow> PhoneManifests => Set<PhoneManifestRow>();

    public DbSet<PhoneKeySealRow> PhoneKeySeals => Set<PhoneKeySealRow>();

    public DbSet<BrowserReaderRequest> BrowserReaderRequests => Set<BrowserReaderRequest>();

    public DbSet<BrowserGrantRow> BrowserGrants => Set<BrowserGrantRow>();

    public DbSet<BrowserGrantWrap> BrowserGrantWraps => Set<BrowserGrantWrap>();

    public DbSet<CredentialGrantRow> CredentialGrants => Set<CredentialGrantRow>();

    public DbSet<CredentialGrantWrap> CredentialGrantWraps => Set<CredentialGrantWrap>();

    public DbSet<PhoneRecoveryRow> PhoneRecoveries => Set<PhoneRecoveryRow>();

    public DbSet<PhoneKitRenewalRow> PhoneKitRenewals => Set<PhoneKitRenewalRow>();

    public DbSet<HistoryRetirement> HistoryRetirements => Set<HistoryRetirement>();

    public DbSet<GroupKey> GroupKeys => Set<GroupKey>();

    public DbSet<KeyWrap> KeyWraps => Set<KeyWrap>();

    public DbSet<Passkey> Passkeys => Set<Passkey>();

    public DbSet<OneTimeToken> OneTimeTokens => Set<OneTimeToken>();

    public DbSet<Device> Devices => Set<Device>();

    public DbSet<ApiCredential> ApiCredentials => Set<ApiCredential>();

    public DbSet<DataKey> DataKeys => Set<DataKey>();

    public DbSet<Sample> Samples => Set<Sample>();

    public DbSet<UploadBatch> UploadBatches => Set<UploadBatch>();

    public DbSet<QueuedWrite> WriteQueue => Set<QueuedWrite>();

    public DbSet<PendingDelete> PendingDeletes => Set<PendingDelete>();

    public DbSet<UploadDay> UploadDays => Set<UploadDay>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<Notice> Notices => Set<Notice>();

    public DbSet<AppleAccount> AppleAccounts => Set<AppleAccount>();

    public DbSet<Webhook> Webhooks => Set<Webhook>();

    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    public DbSet<WebhookUsage> WebhookUsages => Set<WebhookUsage>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ChangeTracker.EnsureOwnedChanges(CurrentUserId);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.EnsureOwnedChanges(CurrentUserId);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums are stored as their names, so rows stay readable and reordering a member cannot change their meaning.
        configurationBuilder.Properties<KeyWrapKind>().HaveConversion<string>();
        configurationBuilder.Properties<TokenPurpose>().HaveConversion<string>();
        configurationBuilder.Properties<WriteOperation>().HaveConversion<string>();
        configurationBuilder.Properties<WriteTier>().HaveConversion<string>();
        configurationBuilder.Properties<ConfirmationMode>().HaveConversion<string>();
        configurationBuilder.Properties<WriteStatus>().HaveConversion<string>();
        configurationBuilder.Properties<NoticeKind>().HaveConversion<string>();
        configurationBuilder.Properties<WebhookState>().HaveConversion<string>();
        configurationBuilder.Properties<WebhookDeliveryStatus>().HaveConversion<string>();
        configurationBuilder.Properties<WebhookEvent>().HaveConversion<string>();
        configurationBuilder.Properties<WebhookMeter>().HaveConversion<string>();
        configurationBuilder.Properties<KeyAuthority>().HaveConversion<string>();
        configurationBuilder.Properties<AccountState>().HaveConversion<string>();
        configurationBuilder.Properties<CredentialPause>().HaveConversion<string>();

        // Groups are the exception: their stored names come from the crypto suite.
        configurationBuilder.Properties<TypeGroup>().HaveConversion<TypeGroupConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(VitalStreamDbContext).Assembly);
        ApplyOwnership(modelBuilder);
        modelBuilder.UseSnakeCaseColumns();
    }
}
