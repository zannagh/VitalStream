// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Serialization;
using VitalStream.Client.Api;
using VitalStream.Client.Json;
using VitalStream.Client.Management;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary>Every hand-written type has exactly the properties of its schema in docs/openapi/v1.json.</summary>
public sealed class OpenApiContractTests
{
    private static readonly JsonElement Schemas = Vectors.LoadFile(Path.Combine("openapi", "v1.json")).GetProperty("components").GetProperty("schemas");

    public static TheoryData<string, string> Pairs() => new()
    {
        { nameof(WhoAmI), "WhoAmIView" },
        { nameof(TypeList), "ApiTypeList" },
        { nameof(TypeSpan), "ApiTypeSpan" },
        { nameof(SyncStatus), "ApiSyncStatus" },
        { nameof(GroupStatus), "ApiGroupStatus" },
        { nameof(SamplePageBody), "ApiSamplePage" },
        { nameof(ChangePageBody), "ApiChangePage" },
        { nameof(SealedKeys), "SealedKeys" },
        { nameof(SealedGroupKey), "SealedGroupKey" },
        { nameof(SealedRecordKey), "SealedRecordKey" },
        { nameof(SealedRecord), "SealedRecord" },
        { nameof(WriteRequest), "ApiWriteRequest" },
        { nameof(SampleWrite), "ApiWrite" },
        { nameof(ManagementKeys), "ApiManagementKeys" },
        { nameof(AgentWrap), "AgentWrap" },
        { nameof(WebhookCreateBody), "ApiWebhookCreate" },
        { nameof(WebhookReissueBody), "ApiWebhookReissue" },
        { nameof(CreatedWebhookBody), "CreatedWebhookView" },
        { nameof(WebhookView), "WebhookView" },
        { nameof(WebhookDelivery), "WebhookDeliveryView" },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void TheType_HasTheSchemasProperties(string type, string schema)
    {
        var clr = typeof(VitalStreamClient).Assembly.GetTypes().Single(t => t.Name == type);
        var ours = ClientJsonContext.Default.GetTypeInfo(clr)!.Properties
            .Where(p => p.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), false) is not [JsonIgnoreAttribute { Condition: JsonIgnoreCondition.Always }])
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal);
        var theirs = Schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);

        Assert.Equal(theirs, ours);
    }
}
