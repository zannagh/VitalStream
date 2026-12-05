// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using VitalStream.Client.Api;
using VitalStream.Client.Json;
using VitalStream.Client.Management;
using VitalStream.Client.Records;
using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Tests;

/// <summary>
/// Every hand-written type matches its schema in docs/openapi/v1.json: the same properties, each of the schema's type
/// and format, nullable where the server may send null, and a value for every property the server requires.
/// </summary>
public sealed class OpenApiContractTests
{
    private static readonly JsonElement Schemas = Vectors.LoadFile(Path.Combine("openapi", "v1.json")).GetProperty("components").GetProperty("schemas");

    private static readonly Dictionary<Type, string> Map = new()
    {
        [typeof(WhoAmI)] = "WhoAmIView",
        [typeof(TypeList)] = "ApiTypeList",
        [typeof(TypeSpan)] = "ApiTypeSpan",
        [typeof(SyncStatus)] = "ApiSyncStatus",
        [typeof(GroupStatus)] = "ApiGroupStatus",
        [typeof(SamplePageBody)] = "ApiSamplePage",
        [typeof(ChangePageBody)] = "ApiChangePage",
        [typeof(SealedKeys)] = "SealedKeys",
        [typeof(SealedGroupKey)] = "SealedGroupKey",
        [typeof(SealedRecordKey)] = "SealedRecordKey",
        [typeof(SealedRecord)] = "SealedRecord",
        [typeof(WriteRequest)] = "ApiWriteRequest",
        [typeof(SampleWrite)] = "ApiWrite",
        [typeof(ManagementKeys)] = "ApiManagementKeys",
        [typeof(AgentWrap)] = "AgentWrap",
        [typeof(WebhookCreateBody)] = "ApiWebhookCreate",
        [typeof(WebhookReissueBody)] = "ApiWebhookReissue",
        [typeof(CreatedWebhookBody)] = "CreatedWebhookView",
        [typeof(WebhookView)] = "WebhookView",
        [typeof(WebhookDelivery)] = "WebhookDeliveryView",
    };

    // Bodies the client only sends: they may be stricter than the schema, which accepts null to answer 400 itself.
    private static readonly HashSet<Type> SentOnly = [typeof(WriteRequest), typeof(WebhookCreateBody), typeof(WebhookReissueBody)];

    // The webhook body is not part of the API document; docs/webhooks.md describes it.
    private static readonly HashSet<Type> NotInTheDocument = [typeof(WebhookMessage)];

    // Sent by the client and read from GET /webhooks/keys. The schema allows null; a null field fails the unsealing.
    private static readonly HashSet<string> Stricter = ["AgentWrap.group", "AgentWrap.enc", "AgentWrap.ciphertext"];

    public static TheoryData<string> Pairs() => new(Map.Keys.Select(t => t.Name));

    [Fact]
    public void EveryTypeOfTheJsonContext_IsMapped()
    {
        var reachable = new HashSet<Type>();
        foreach (var type in typeof(ClientJsonContext).GetProperties().Select(p => p.PropertyType).Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(JsonTypeInfo<>)))
        {
            Collect(type.GetGenericArguments()[0], reachable);
        }

        Assert.Empty(reachable.Where(t => !Map.ContainsKey(t) && !NotInTheDocument.Contains(t)).Select(t => t.Name));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void TheType_MatchesItsSchema(string name)
    {
        var type = Map.Keys.Single(t => t.Name == name);
        var schema = Schemas.GetProperty(Map[type]);
        var ours = Properties(type).ToDictionary(p => p.Name);
        var required = schema.TryGetProperty("required", out var list) ? list.EnumerateArray().Select(r => r.GetString()!).ToHashSet() : [];

        Assert.Equal(schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal), ours.Keys.Order(StringComparer.Ordinal));
        foreach (var property in schema.GetProperty("properties").EnumerateObject())
        {
            var info = ours[property.Name];
            var where = $"{type.Name}.{property.Name}";
            Assert.True(Kind(info.PropertyType) == Kind(property.Value), $"{where}: {Kind(info.PropertyType)} but the schema says {Kind(property.Value)}");
            var schemaNull = property.Value.TryGetProperty("nullable", out var n) && n.GetBoolean();
            var ourNull = IsNullable(info);
            if (SentOnly.Contains(type) || Stricter.Contains(where))
            {
                Assert.True(!ourNull || schemaNull, $"{where} may be null but the schema refuses null");
                Assert.True(!required.Contains(property.Name) || !ourNull || NeverIgnored(info), $"{where} is required but left out when null");
            }
            else
            {
                Assert.True(ourNull == schemaNull || (!required.Contains(property.Name) && ourNull), $"{where}: nullable {ourNull} but the schema says {schemaNull}");
                Assert.True(required.Contains(property.Name) || ourNull, $"{where} may be missing but cannot hold null");
            }
        }
    }

    private static IEnumerable<JsonPropertyInfo> Properties(Type type) =>
        ClientJsonContext.Default.GetTypeInfo(type)!.Properties.Where(p => Ignore(p)?.Condition != JsonIgnoreCondition.Always);

    private static JsonIgnoreAttribute? Ignore(JsonPropertyInfo property) =>
        property.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), false).OfType<JsonIgnoreAttribute>().FirstOrDefault();

    private static bool NeverIgnored(JsonPropertyInfo property) => Ignore(property)?.Condition == JsonIgnoreCondition.Never;

    private static bool IsNullable(JsonPropertyInfo property) =>
        Nullable.GetUnderlyingType(property.PropertyType) is not null
        || (property.AttributeProvider is PropertyInfo clr && new NullabilityInfoContext().Create(clr).ReadState == NullabilityState.Nullable);

    private static string Kind(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (Map.TryGetValue(type, out var schema))
        {
            return "ref " + schema;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            return "array of " + Kind(type.GetGenericArguments()[0]);
        }

        return type == typeof(string) ? "string" : type == typeof(Guid) ? "string uuid" : type == typeof(DateTimeOffset) ? "string date-time"
            : type == typeof(byte[]) ? "string byte" : type == typeof(long) ? "int64" : type == typeof(int) ? "int32"
            : type == typeof(double) ? "double" : type == typeof(bool) ? "boolean" : "unknown " + type.Name;
    }

    private static string Kind(JsonElement schema)
    {
        if (schema.TryGetProperty("$ref", out var reference))
        {
            var name = reference.GetString()!.Split('/')[^1];
            return Schemas.GetProperty(name).TryGetProperty("enum", out _) ? "string" : "ref " + name;
        }

        var type = schema.TryGetProperty("type", out var t) ? t.GetString() : null;
        var format = schema.TryGetProperty("format", out var f) ? f.GetString() : null;
        return type switch
        {
            "array" => "array of " + Kind(schema.GetProperty("items")),
            "string" => format is null ? "string" : "string " + format,
            "boolean" => "boolean",
            _ => format ?? "unknown",
        };
    }

    private static void Collect(Type type, HashSet<Type> seen)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                Collect(argument, seen);
            }

            return;
        }

        if (type.Namespace?.StartsWith("VitalStream.Client", StringComparison.Ordinal) != true || !seen.Add(type))
        {
            return;
        }

        foreach (var property in ClientJsonContext.Default.GetTypeInfo(type)!.Properties)
        {
            Collect(property.PropertyType, seen);
        }
    }
}
