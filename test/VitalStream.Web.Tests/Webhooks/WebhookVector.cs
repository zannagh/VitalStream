// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The recorded synthetic delivery of <c>test/vectors/vs1/webhook-delivery.json</c>.</summary>
internal sealed record WebhookVector(string Description, string Secret, string PrivateKey, string DeliveryId, string Timestamp, string Signature, string Body, string[] Payloads)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string File => Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "webhook-delivery.json");

    public static WebhookVector Load() => JsonSerializer.Deserialize<WebhookVector>(System.IO.File.ReadAllText(File), Options)!;

    public void Save() => System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, Options) + "\n");
}
