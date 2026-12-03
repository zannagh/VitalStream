// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>The owner's webhook pauses, kept in the anchor file, outside Postgres.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Records the owner's pause. Call before the row changes; throws <see cref="IOException"/> when it cannot be written durably.</summary>
    public void PauseWebhook(Guid userId, Guid webhookId) =>
        ChangeOrAdd(userId, entry => !entry.PausedWebhooks.Contains(webhookId), entry => entry.PausedWebhooks.Add(webhookId));

    /// <summary>Forgets a pause, because the owner resumed the webhook.</summary>
    public void ResumeWebhook(Guid userId, Guid webhookId) =>
        ChangeOrAdd(userId, entry => entry.PausedWebhooks.Contains(webhookId), entry => entry.PausedWebhooks.Remove(webhookId));

    /// <summary>Whether the owner paused the webhook.</summary>
    public bool IsWebhookPaused(Guid userId, Guid webhookId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.PausedWebhooks.Contains(webhookId) == true;
        }
    }

    /// <summary>Records that the owner deletes the webhook. Call before its rows are looked up.</summary>
    public void DeleteWebhook(Guid userId, Guid webhookId) =>
        ChangeOrAdd(userId, entry => !entry.DeletedWebhooks.Contains(webhookId), entry => entry.DeletedWebhooks.Add(webhookId));

    /// <summary>Whether the owner deleted the webhook, so no key of it is believed again.</summary>
    public bool IsWebhookDeleted(Guid userId, Guid webhookId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.DeletedWebhooks.Contains(webhookId) == true;
        }
    }
}
