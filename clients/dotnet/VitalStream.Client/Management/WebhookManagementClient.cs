// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Http;
using VitalStream.Client.Json;
using VitalStream.Client.Records;
using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Management;

/// <summary>
/// Sets up webhooks with a management key. The account's phone holds the group keys: a webhook is made without any, and
/// sends nothing until the owner approves it on the phone.
/// </summary>
public sealed class WebhookManagementClient
{
    private const string Root = "webhooks";

    private readonly ApiTransport transport;

    /// <summary>Initializes a new instance of the <see cref="WebhookManagementClient"/> class.</summary>
    /// <param name="http">The HTTP client; reuse one per process.</param>
    /// <param name="baseAddress">The server, for example <c>https://your-server</c>.</param>
    /// <param name="key">The management key.</param>
    /// <param name="agentKey">The private key whose public key the management key was made with. Nothing is sealed with it
    /// any more, since the phone holds the keys; it is still checked to be there.</param>
    /// <param name="options">How a 429 is retried.</param>
    public WebhookManagementClient(HttpClient http, Uri baseAddress, ManagementKey key, ReceiverKey agentKey, VitalStreamClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(agentKey);
        transport = new ApiTransport(http, baseAddress, key.Token, options);
    }

    /// <summary>What the key may hand out: no group keys, and <see cref="ManagementKeys.AwaitsPhone"/>.</summary>
    public Task<ManagementKeys> GetKeysAsync(CancellationToken cancellationToken = default) =>
        transport.GetAsync(Root + "/keys", ClientJsonContext.Default.ManagementKeys, cancellationToken);

    /// <summary>The webhooks this key may see.</summary>
    public Task<IReadOnlyList<WebhookView>> ListAsync(CancellationToken cancellationToken = default) =>
        transport.GetAsync(Root, ClientJsonContext.Default.IReadOnlyListWebhookView, cancellationToken);

    /// <summary>One webhook.</summary>
    public Task<WebhookView> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.GetAsync(Path(id), ClientJsonContext.Default.WebhookView, cancellationToken);

    /// <summary>
    /// Creates a webhook, which waits for the phone's approval. The answer holds its signing secret, once. Throws
    /// <see cref="InvalidOperationException"/> before anything is made when the server does not say that the account's
    /// phone holds the keys.
    /// </summary>
    public async Task<CreatedWebhook> CreateAsync(WebhookSpec spec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        CheckPublicKey(spec.ReceiverPublicKey);
        var keys = await GetKeysAsync(cancellationToken).ConfigureAwait(false);
        if (!keys.AwaitsPhone)
        {
            throw new InvalidOperationException("The server does not say that the account's phone holds the keys; this client makes webhooks only for such accounts.");
        }

        var body = new WebhookCreateBody(
            spec.Name, spec.Url, spec.ReceiverPublicKey, spec.Groups, spec.ExpiresInDays, Guid.NewGuid(), [], spec.LocationEvents, spec.CollectMinutes);
        var created = await transport.SendJsonAsync(
            HttpMethod.Post, Root, body, ClientJsonContext.Default.WebhookCreateBody, ClientJsonContext.Default.CreatedWebhookBody, cancellationToken).ConfigureAwait(false);
        return Created(created);
    }

    /// <summary>Pauses a webhook.</summary>
    public Task PauseAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.SendEmptyAsync(HttpMethod.Post, Path(id) + "/pause", cancellationToken);

    /// <summary>Resumes a webhook. 409 when its owner paused it: only they can resume it.</summary>
    public Task ResumeAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.SendEmptyAsync(HttpMethod.Post, Path(id) + "/resume", cancellationToken);

    /// <summary>Sends a test ping.</summary>
    public Task PingAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.SendEmptyAsync(HttpMethod.Post, Path(id) + "/ping", cancellationToken);

    /// <summary>Deletes a webhook.</summary>
    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.SendEmptyAsync(HttpMethod.Delete, Path(id), cancellationToken);

    /// <summary>The delivery log of the last 7 days.</summary>
    public Task<IReadOnlyList<WebhookDelivery>> GetDeliveriesAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.GetAsync(Path(id) + "/deliveries", ClientJsonContext.Default.IReadOnlyListWebhookDelivery, cancellationToken);

    /// <summary>Sends a delivery again.</summary>
    public Task RedeliverAsync(Guid id, Guid deliveryId, CancellationToken cancellationToken = default) =>
        transport.SendEmptyAsync(HttpMethod.Post, Path(id) + "/deliveries/" + deliveryId.ToString("D") + "/redeliver", cancellationToken);

    private static string Path(Guid id) => Root + "/" + id.ToString("D");

    private static void CheckPublicKey(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Convert.TryFromBase64String(text.Trim(), new byte[32], out var written) || written != 32)
        {
            throw new ArgumentException("The receiver's public key is not 32 bytes in base64.", nameof(text));
        }
    }

    private static CreatedWebhook Created(CreatedWebhookBody body) => new(body.Id, WebhookSecret.Parse(body.Secret), body.ExpiresAt, body.AwaitsPhone);
}
