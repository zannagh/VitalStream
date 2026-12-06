// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Limits;

/// <summary>The per-client limits of sign-in, held in this process (the instance runs as one replica).</summary>
public sealed class IdentityLimiters(TimeProvider time)
{
    /// <summary>Requests per client and minute to <c>/auth</c>, except reads with a valid session.</summary>
    public const int AuthRequestsPerMinute = 30;

    /// <summary>
    /// Session cookies per client and minute that named no live session. Checked before the cookie is looked up, so
    /// random cookies cannot turn into unlimited database reads; valid sessions are never charged.
    /// </summary>
    public const int SessionLookupsPerMinute = 300;

    /// <summary>Sign-up starts per client and hour, invited or not.</summary>
    public const int SignUpsPerHour = 10;

    /// <summary>Account setup starts per account and window, each one a 128 MiB Argon2id run.</summary>
    public const int SetupStartsPerWindow = 5;

    /// <summary>Unlock attempts per client and window, right or wrong.</summary>
    public const int UnlockAttemptsPerWindow = 20;

    /// <summary>Wrong passphrases per account and window; after that the account waits for the window to end.</summary>
    public const int UnlockFailuresPerWindow = 5;

    /// <summary>Enrollment attempts per client and window, with a pairing code right or wrong.</summary>
    public const int EnrollmentsPerWindow = 10;

    /// <summary>Malformed credentials, or ones naming no device, per client and window.</summary>
    public const int UnknownCredentialsPerWindow = 300;

    /// <summary>Refused credentials of one existing device per client and window.</summary>
    public const int DeviceFailuresPerWindow = 30;

    /// <summary>Sync requests per device and minute.</summary>
    public const int DeviceRequestsPerMinute = 120;

    /// <summary>Refused secrets of one existing API credential (wrong, revoked or expired) per client and window.</summary>
    public const int CredentialFailuresPerWindow = 30;

    /// <summary>
    /// Sample rows a browser reader may ask for per minute: a chart reads up to 31 days at once (about 20,000 heart-rate
    /// samples), so more than an API credential's budget, still bounded.
    /// </summary>
    public const int BrowserGrantRowsPerMinute = 60_000;

    /// <summary>Refused browser reader checks (bad grant id, MAC, time or a grant not in force) per session and window.</summary>
    public const int BrowserGrantFailuresPerWindow = 30;

    /// <summary>API requests per credential and minute.</summary>
    public const int CredentialRequestsPerMinute = 120;

    /// <summary>Write requests per API credential and minute; the daily budget is counted in the database.</summary>
    public const int CredentialWritesPerMinute = 20;

    /// <summary>
    /// Sample rows an API credential may ask for per minute. A page is charged its requested size before it is read,
    /// listing types or the sync status a fixed amount, so no credential can make the server decrypt without bound.
    /// </summary>
    public const int CredentialRowsPerMinute = 10_000;

    /// <summary>
    /// Chart reads per client and per account and minute. Apart from <see cref="AuthRequestsPerMinute"/>, so zooming around
    /// never uses up what sign-in, unlock and lock need.
    /// </summary>
    public const int SeriesRequestsPerMinute = 60;

    /// <summary>Client keys each limiter tracks at most.</summary>
    public const int MaxClients = 50_000;

    /// <summary>The window of the per-account limits and of the per-client unlock limit.</summary>
    public static readonly TimeSpan AccountWindow = TimeSpan.FromMinutes(15);

    public ClientLimiter Auth { get; } = new(AuthRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    public ClientLimiter SeriesClients { get; } = new(SeriesRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>Gets the per-account limit of chart reads; its keys are <see cref="AccountKey"/>s.</summary>
    public ClientLimiter SeriesAccounts { get; } = new(SeriesRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    public ClientLimiter SignUps { get; } = new(SignUpsPerHour, TimeSpan.FromHours(1), MaxClients, time);

    public ClientLimiter UnlockAttempts { get; } = new(UnlockAttemptsPerWindow, AccountWindow, MaxClients, time);

    /// <summary>Gets the per-account failure limit; its keys are <see cref="AccountKey"/>s.</summary>
    public ClientLimiter UnlockFailures { get; } = new(UnlockFailuresPerWindow, AccountWindow, MaxClients, time);

    public ClientLimiter SessionLookups { get; } = new(SessionLookupsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>Gets the per-account limit of wrong recovery codes; its keys are <see cref="AccountKey"/>s.</summary>
    public ClientLimiter RecoveryFailures { get; } = new(UnlockFailuresPerWindow, AccountWindow, MaxClients, time);

    /// <summary>Gets the per-account limit of setup starts; its keys are <see cref="AccountKey"/>s.</summary>
    public ClientLimiter SetupStarts { get; } = new(SetupStartsPerWindow, AccountWindow, MaxClients, time);

    public ClientLimiter Enrollments { get; } = new(EnrollmentsPerWindow, AccountWindow, MaxClients, time);

    public ClientLimiter UnknownCredentials { get; } = new(UnknownCredentialsPerWindow, AccountWindow, MaxClients, time);

    /// <summary>Gets the per-device failure limit; its keys are <see cref="DeviceAtClientKey"/>s.</summary>
    public ClientLimiter DeviceFailures { get; } = new(DeviceFailuresPerWindow, AccountWindow, MaxClients, time);

    /// <summary>Gets the per-device request limit; its keys are <see cref="DeviceKey"/>s.</summary>
    public ClientLimiter DeviceRequests { get; } = new(DeviceRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>Gets the per-credential failure limit; its keys are <see cref="CredentialAtClientKey"/>s.</summary>
    public ClientLimiter CredentialFailures { get; } = new(CredentialFailuresPerWindow, AccountWindow, MaxClients, time);

    /// <summary>Gets the per-grant row budget of browser readers; its keys are <see cref="BrowserGrantKey"/>s.</summary>
    public ClientLimiter BrowserGrantRows { get; } = new(BrowserGrantRowsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>Gets the per-session limit of refused browser reader checks; its keys are <see cref="SessionKey"/>s.</summary>
    public ClientLimiter BrowserGrantFailures { get; } = new(BrowserGrantFailuresPerWindow, AccountWindow, MaxClients, time);

    /// <summary>Gets the per-credential request limit; its keys are <see cref="CredentialKey"/>s.</summary>
    public ClientLimiter CredentialRequests { get; } = new(CredentialRequestsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>Gets the per-credential write limit; its keys are <see cref="CredentialKey"/>s.</summary>
    public ClientLimiter CredentialWrites { get; } = new(CredentialWritesPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>Gets the per-credential row budget; its keys are <see cref="CredentialKey"/>s.</summary>
    public ClientLimiter CredentialRows { get; } = new(CredentialRowsPerMinute, TimeSpan.FromMinutes(1), MaxClients, time);

    /// <summary>The limiter key of a browser reader grant, distinct from credential and session keys.</summary>
    public static IReadOnlyList<string> BrowserGrantKey(Guid grantId) => ["browser-grant:" + grantId.ToString("N")];

    /// <summary>The limiter key of a signed-in session, distinct from credential, device, account and client address keys.</summary>
    public static IReadOnlyList<string> SessionKey(Guid sessionId) => ["session:" + sessionId.ToString("N")];

    /// <summary>The limiter key of an API credential, distinct from device, account and client address keys.</summary>
    public static IReadOnlyList<string> CredentialKey(Guid credentialId) => ["credential:" + credentialId.ToString("N")];

    /// <summary>The keys of one API credential at one client address, finest first like the address's own keys.</summary>
    public static IReadOnlyList<string> CredentialAtClientKey(Guid credentialId, IReadOnlyList<string> client) =>
        [.. client.Select(key => "credential:" + credentialId.ToString("N") + "@" + key)];

    /// <summary>The limiter key of a device, distinct from account and client address keys.</summary>
    public static IReadOnlyList<string> DeviceKey(Guid deviceId) => ["device:" + deviceId.ToString("N")];

    /// <summary>The keys of one device at one client address, finest first like the address's own keys.</summary>
    public static IReadOnlyList<string> DeviceAtClientKey(Guid deviceId, IReadOnlyList<string> client) =>
        [.. client.Select(key => "device:" + deviceId.ToString("N") + "@" + key)];

    /// <summary>The limiter key of an account, distinct from every client address key.</summary>
    public static IReadOnlyList<string> AccountKey(Guid userId) => ["account:" + userId.ToString("N")];
}
