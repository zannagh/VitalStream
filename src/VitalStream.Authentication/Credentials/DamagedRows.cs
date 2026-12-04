// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Values nobody can even read (a year past 9999 or before 1, an array of arrays, a webhook state that does not exist) would
/// fail every query that loads the row. Only a database writer makes them. Such a key or webhook loses its tag, so it is refused and shown as tampered, and
/// gets a readable value in their place; call before rows are loaded. Whatever is made up here only takes rights away.
/// </summary>
public static class DamagedRows
{
    public static async Task MarkAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.Database.ExecuteSqlAsync(
            $"""
            UPDATE api_credentials SET
                row_mac = NULL,
                scopes = CASE WHEN array_ndims(scopes) > 1 THEN ARRAY[]::text[] ELSE scopes END,
                known_networks = CASE WHEN array_ndims(known_networks) > 1 THEN ARRAY[]::text[] ELSE known_networks END,
                created_at = CASE WHEN created_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN created_at ELSE now() END,
                expires_at = CASE WHEN expires_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN expires_at ELSE '9999-01-01 00:00:00+00' END,
                last_used_at = CASE WHEN last_used_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN last_used_at END,
                muted_at = CASE WHEN muted_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN now() ELSE muted_at END,
                revoked_at = CASE WHEN revoked_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN now() ELSE revoked_at END
            WHERE user_id = {userId} AND (
                array_ndims(scopes) > 1 OR array_ndims(known_networks) > 1
                OR created_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' OR expires_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR last_used_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' OR muted_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR revoked_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00')
            """,
            cancellationToken);
        await MarkHooksAsync(context, userId, cancellationToken);
    }

    // The states are read from the enum, as they are stored, so a new one is never taken for a damaged one.
    private static Task MarkHooksAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        var states = Enum.GetNames<WebhookState>();
        return context.Database.ExecuteSqlAsync(
            $"""
            UPDATE webhooks SET
                row_mac = NULL,
                state = CASE WHEN state = ANY({states}) THEN state ELSE {nameof(WebhookState.Stopped)} END,
                created_at = CASE WHEN created_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN created_at ELSE now() END,
                next_attempt_at = CASE WHEN next_attempt_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN next_attempt_at END,
                caught_up_at = CASE WHEN caught_up_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN caught_up_at ELSE now() END,
                last_turn_at = CASE WHEN last_turn_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN last_turn_at END,
                last_success_at = CASE WHEN last_success_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN last_success_at END,
                idle_notified_at = CASE WHEN idle_notified_at BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN idle_notified_at END,
                leased_until = CASE WHEN leased_until BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00' THEN leased_until END
            WHERE user_id = {userId} AND (
                state <> ALL({states})
                OR created_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR next_attempt_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR caught_up_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR last_turn_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR last_success_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR idle_notified_at NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00'
                OR leased_until NOT BETWEEN '0001-01-02 00:00:00+00' AND '9999-12-30 00:00:00+00')
            """,
            cancellationToken);
    }
}
