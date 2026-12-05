// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Serialization;
using VitalStream.Client.Api;
using VitalStream.Client.Management;
using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Json;

/// <summary>Source-generated JSON for every type the client reads or writes.</summary>
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WebhookMessage))]
[JsonSerializable(typeof(WhoAmI))]
[JsonSerializable(typeof(TypeList))]
[JsonSerializable(typeof(SyncStatus))]
[JsonSerializable(typeof(SamplePageBody))]
[JsonSerializable(typeof(ChangePageBody))]
[JsonSerializable(typeof(WriteRequest))]
[JsonSerializable(typeof(SampleWrite))]
[JsonSerializable(typeof(ManagementKeys))]
[JsonSerializable(typeof(WebhookCreateBody))]
[JsonSerializable(typeof(WebhookReissueBody))]
[JsonSerializable(typeof(CreatedWebhookBody))]
[JsonSerializable(typeof(WebhookView))]
[JsonSerializable(typeof(IReadOnlyList<WebhookView>))]
[JsonSerializable(typeof(IReadOnlyList<WebhookDelivery>))]
internal sealed partial class ClientJsonContext : JsonSerializerContext
{
}
