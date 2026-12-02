// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Api;

/// <summary>Two recorded pages of <c>GET /api/v1/samples</c>, all made up: <c>test/vectors/vs1/api-pages.json</c>.</summary>
internal sealed record ApiVector(string Description, string PrivateKey, string Type, string[] Pages, string[] Payloads)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static string FilePath => Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "api-pages.json");

    public static ApiVector Load() => JsonSerializer.Deserialize<ApiVector>(File.ReadAllText(FilePath), Options)!;

    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options) + "\n");
}
