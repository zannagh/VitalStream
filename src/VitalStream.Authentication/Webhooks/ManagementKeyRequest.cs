// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Webhooks;

/// <summary>A management key the owner asks for: what it may do, which groups it may hand out, for how long,
/// and the agent's public key. Location and device data must be confirmed, as for an API key.</summary>
public sealed record ManagementKeyRequest(string? Name, bool Manage, bool ReadDeliveries, IReadOnlyList<string?>? Groups, int? ExpiresInHours, string? PublicKey, IReadOnlyList<string?>? ConfirmedGroups = null)
{
    public const int DefaultHours = 24;

    public const int MaxHours = 7 * 24;

    public override string ToString() => nameof(ManagementKeyRequest);

    /// <summary>The scopes asked for, sorted; null when nothing or anything unknown is asked for.</summary>
    public string[]? Scopes()
    {
        if (Groups is not { Count: > 0 and <= 64 } || (!Manage && !ReadDeliveries) || Groups.Any(g => !TypeGroupNames.TryParse(g, out _))
            || Groups.Any(g => ContextData.IsContextGroup(g) && ConfirmedGroups?.Contains(g) != true))
        {
            return null;
        }

        var scopes = new SortedSet<string>(Groups.Select(g => CredentialScopes.GrantPrefix + g), StringComparer.Ordinal);
        if (Manage)
        {
            scopes.Add(CredentialScopes.ManageWebhooks);
        }

        if (ReadDeliveries)
        {
            scopes.Add(CredentialScopes.ReadDeliveries);
        }

        return [.. scopes];
    }
}
