// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Http;
using VitalStream.Client.Json;
using VitalStream.Client.Records;
using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Management;

/// <summary>
/// Sets up webhooks with a management key. Creating one and making a new secret lock the group keys to the receiver
/// here, with the agent's private key; VitalStream can open neither.
/// </summary>
public sealed class WebhookManagementClient
{
    private const string Root = "webhooks";

    private readonly ApiTransport transport;
    private readonly ReceiverKey agentKey;

    /// <summary>Initializes a new instance of the <see cref="WebhookManagementClient"/> class.</summary>
    /// <param name="http">The HTTP client; reuse one per process.</param>
    /// <param name="baseAddress">The server, for example <c>https://your-server</c>.</param>
    /// <param name="key">The management key.</param>
    /// <param name="agentKey">The private key whose public key the management key was made with.</param>
    /// <param name="options">How a 429 is retried.</param>
    public WebhookManagementClient(HttpClient http, Uri baseAddress, ManagementKey key, ReceiverKey agentKey, VitalStreamClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(agentKey);
        transport = new ApiTransport(http, baseAddress, key.Token, options);
        this.agentKey = agentKey;
    }

    /// <summary>The group keys, locked to the agent.</summary>
    public Task<ManagementKeys> GetKeysAsync(CancellationToken cancellationToken = default) =>
        transport.GetAsync(Root + "/keys", ClientJsonContext.Default.ManagementKeys, cancellationToken);

    /// <summary>The webhooks this key may see.</summary>
    public Task<IReadOnlyList<WebhookView>> ListAsync(CancellationToken cancellationToken = default) =>
        transport.GetAsync(Root, ClientJsonContext.Default.IReadOnlyListWebhookView, cancellationToken);

    /// <summary>One webhook.</summary>
    public Task<WebhookView> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        transport.GetAsync(Path(id), ClientJsonContext.Default.WebhookView, cancellationToken);

    /// <summary>Creates a webhook. The answer holds its signing secret, once.</summary>
    public async Task<CreatedWebhook> CreateAsync(WebhookSpec spec, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var keys = await GetKeysAsync(cancellationToken).ConfigureAwait(false);
        var (credentialId, wraps) = AgentSealing.Seal(keys, agentKey, spec.ReceiverPublicKey, spec.Groups);
        var body = new WebhookCreateBody(
            spec.Name, spec.Url, spec.ReceiverPublicKey, spec.Groups, spec.ExpiresInDays, credentialId, wraps, spec.LocationEvents, spec.CollectMinutes);
        var created = await transport.SendJsonAsync(
            HttpMethod.Post, Root, body, ClientJsonContext.Default.WebhookCreateBody, ClientJsonContext.Default.CreatedWebhookBody, cancellationToken).ConfigureAwait(false);
        return Created(created);
    }

    /// <summary>A new signing secret; the receiver's public key and the groups may change too.</summary>
    public async Task<CreatedWebhook> RotateAsync(Guid id, string receiverPublicKey, IReadOnlyList<string> groups, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var keys = await GetKeysAsync(cancellationToken).ConfigureAwait(false);
        var (credentialId, wraps) = AgentSealing.Seal(keys, agentKey, receiverPublicKey, groups);
        var body = new WebhookReissueBody(receiverPublicKey, groups, credentialId, wraps);
        var created = await transport.SendJsonAsync(
            HttpMethod.Post, Path(id) + "/rotate", body, ClientJsonContext.Default.WebhookReissueBody, ClientJsonContext.Default.CreatedWebhookBody, cancellationToken).ConfigureAwait(false);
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

    private static CreatedWebhook Created(CreatedWebhookBody body) => new(body.Id, WebhookSecret.Parse(body.Secret), body.ExpiresAt, body.AwaitsPhone);
}
