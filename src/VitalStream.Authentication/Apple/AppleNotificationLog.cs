// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The Apple notifications acted on within the last <see cref="Retention"/>, by hash only, in a file next to the
/// manifest anchor (<see cref="FileName"/>), so a replayed notification does nothing a second time, also after a
/// restart. Notifications older than <see cref="AppleNotifications.MaxAge"/> are refused anyway, so remembering them
/// longer than the retention is not needed.
/// </summary>
public sealed class AppleNotificationLog(IOptions<InstanceKeyOptions> options, TimeProvider time)
{
    public const string FileName = "apple-notifications.json";

    public static readonly TimeSpan Retention = TimeSpan.FromHours(1);

    private readonly Lock gate = new();

    private Dictionary<Guid, SeenNotification>? entries;

    private string Path => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(options.Value.AnchorFile))!, FileName);

    /// <summary>The key of <paramref name="text"/>: the first 16 bytes of its SHA-256.</summary>
    public static Guid KeyOf(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));

    public bool Contains(Guid key)
    {
        lock (gate)
        {
            return Load().TryGetValue(key, out var seen) && seen.SeenAt + Retention > time.GetUtcNow();
        }
    }

    /// <summary>Records <paramref name="keys"/> as acted on now, and forgets entries past the retention.</summary>
    public void Record(params Guid[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var now = time.GetUtcNow();
        lock (gate)
        {
            var next = Load().Where(e => e.Value.SeenAt + Retention > now).ToDictionary();
            foreach (var key in keys)
            {
                next[key] = new SeenNotification { SeenAt = now };
            }

            DurableJsonFile.Write(Path, next);
            entries = next;
        }
    }

    private Dictionary<Guid, SeenNotification> Load() => entries ??= DurableJsonFile.Read<SeenNotification>(Path);
}
