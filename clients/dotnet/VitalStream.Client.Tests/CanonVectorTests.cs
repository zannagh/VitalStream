// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Client.Crypto;

namespace VitalStream.Client.Tests;

public sealed class CanonVectorTests
{
    [Fact]
    public void EveryCase_EncodesToTheVectorBytes()
    {
        foreach (var vector in Vectors.Load("vs1/canon.json").GetProperty("cases").EnumerateArray())
        {
            var fields = vector.GetProperty("fields").EnumerateArray().Select(Field).ToArray();

            Assert.Equal(vector.Text("encoded"), Convert.ToHexStringLower(Canon.Encode(fields)));
        }
    }

    private static object Field(JsonElement field)
    {
        var property = field.EnumerateObject().Single();
        var value = property.Value.GetString()!;
        return property.Name switch
        {
            "utf8" => value,
            "hex" => Convert.FromHexString(value),
            "uuid" => Guid.Parse(value),
            "int64" => long.Parse(value, CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException("Unknown canon field " + property.Name),
        };
    }
}
