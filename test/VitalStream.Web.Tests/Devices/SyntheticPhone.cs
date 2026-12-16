// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using NSec.Cryptography;
using VitalStream.Authentication.Devices;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Sync;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A phone as the sync API sees it: an X25519 key, its secrets and its credential. It sends no cookies and no Origin,
/// and keeps one proposed secret until it is used, as the app does.
/// </summary>
internal sealed class SyntheticPhone : IDisposable
{
    private readonly HttpClient client;

    private SyntheticPhone(IdentityHost host)
    {
        client = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri(TestHost.PublicOrigin),
        });
    }

    public Guid DeviceId { get; private set; }

    public byte[] Secret { get; private set; } = RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);

    public byte[]? Pending { get; set; }

    public string Credential => DeviceCredential.Format(DeviceId, Secret);

    /// <summary>
    /// A phone that enrolled with a fresh code from <paramref name="browser"/>, which must be unlocked, with
    /// <paramref name="deviceKey"/> as its X25519 key if given (to open what is sealed to it), a throwaway one otherwise.
    /// </summary>
    public static async Task<SyntheticPhone> PairAsync(IdentityHost host, Browser browser, Key? deviceKey = null)
    {
        var phone = new SyntheticPhone(host);
        var offer = await browser.PostForJsonAsync("/account/devices/pairing");
        var code = offer.GetProperty("code").GetString()!;
        using var enrolled = await phone.EnrollAsync(code, deviceKey is null ? null : EnrollBody(code, phone.Secret, deviceKey));
        enrolled.EnsureSuccessStatusCode();
        phone.DeviceId = (await enrolled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deviceId").GetGuid();
        return phone;
    }

    public static SyntheticPhone Unenrolled(IdentityHost host) => new(host);

    /// <summary>A phone for a device row someone wrote straight into the database, with a secret they know.</summary>
    public static SyntheticPhone Forged(IdentityHost host, Guid deviceId, byte[] secret) => new(host) { DeviceId = deviceId, Secret = secret };

    public static object EnrollBody(string code, byte[] secret)
    {
        using var key = GroupKeys.Create();
        return EnrollBody(code, secret, key);
    }

    public static object EnrollBody(string code, byte[] secret, Key key) => new
    {
        code,
        model = "SyntheticPhone1,1",
        osVersion = "0.0",
        publicKey = GroupKeys.PublicKeyBytes(key),
        secretHash = DeviceCredential.Hash(secret),
    };

    public Task<HttpResponseMessage> EnrollAsync(string code, object? body = null) =>
        client.PostAsJsonAsync("/sync/v1/devices", body ?? EnrollBody(code, Secret));

    /// <summary>
    /// Enrols with a setup code, with <paramref name="deviceKey"/> as its X25519 key if given (to open what is sealed to it);
    /// on success the phone takes the device id it was given.
    /// </summary>
    public Task<HttpResponseMessage> EnrolForSetupAsync(string code, Key? deviceKey = null) => EnrolWithCodeAsync("/sync/v1/setup/enrol", code, deviceKey);

    /// <summary>Enrols as the recovery device with the code of a recovery QR; on success the phone takes its device id.</summary>
    public Task<HttpResponseMessage> EnrolForRecoveryAsync(string code) => EnrolWithCodeAsync("/sync/v1/recovery/enrol", code);

    /// <summary>Sends with <paramref name="credential"/> (default: the current one) and, if given, a proposed next secret.</summary>
    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string? credential = null,
        byte[]? propose = null,
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + (credential ?? Credential));
        if (propose is not null)
        {
            request.Headers.Add(SyncPaths.NextSecretHeader, Base64Url.EncodeToString(DeviceCredential.Hash(propose)));
        }

        return await client.SendAsync(request, cancellationToken);
    }

    public Task<HttpResponseMessage> GetAsync(string path, byte[]? propose = null) => SendAsync(HttpMethod.Get, path, propose: propose);

    /// <summary>One rotation as the app does it: propose, then use the proposed secret. Returns the replaced secret.</summary>
    public async Task<byte[]> RotateAsync()
    {
        Pending ??= RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);
        using (var proposed = await GetAsync("/sync/v1/notices", Pending))
        {
            proposed.EnsureSuccessStatusCode();
        }

        var old = Secret;
        (Secret, Pending) = (Pending, null);
        using var promoted = await GetAsync("/sync/v1/notices");
        promoted.EnsureSuccessStatusCode();
        return old;
    }

    public void Dispose() => client.Dispose();

    private async Task<HttpResponseMessage> EnrolWithCodeAsync(string path, string code, Key? deviceKey = null)
    {
        var response = await client.PostAsJsonAsync(path, deviceKey is null ? EnrollBody(code, Secret) : EnrollBody(code, Secret, deviceKey));
        if (response.IsSuccessStatusCode)
        {
            DeviceId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deviceId").GetGuid();
        }

        return response;
    }
}
