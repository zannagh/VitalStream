// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Writes;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// The picker's units against the shared <c>test/vectors/upload-units.json</c>, which the Swift tests check against
/// HealthKit: the page shows what the phone stores, and explains it where the write catalogue says percent.
/// </summary>
public sealed class UploadUnitTests
{
    [Fact]
    public void ForEveryWritableQuantity_ThePickerShowsTheStoredUnit_AndExplainsAPercentage()
    {
        var path = Path.Combine(RepositoryPaths.Root(), "test", "vectors", "upload-units.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var listed = document.RootElement.GetProperty("types").EnumerateObject().ToDictionary(t => t.Name, t => t.Value);
        var quantities = WritableTypes.All.Where(t => WritableTypes.TryGet(t, out var w) && !w.IsCategory);

        Assert.Equal(quantities.Order(StringComparer.Ordinal), listed.Keys.Order(StringComparer.Ordinal));
        foreach (var (type, entry) in listed)
        {
            Assert.True(WritableTypes.TryGet(type, out var writable));
            var catalog = entry.GetProperty("catalog").GetString()!;
            var stored = entry.GetProperty("stored").GetString()!;
            var payload = JsonSerializer.Serialize(new { value = 1, unit = stored });
            var sample = new DecryptedSample(0, 0, payload, false, false, Guid.NewGuid());

            Assert.Equal(catalog, writable.Unit);
            Assert.Equal(stored, TypeUnits.From(new Dictionary<string, DecryptedSample> { [type] = sample })[type]);
            Assert.Equal(catalog == "%", TypeUnits.Note(type, stored) is not null);
        }
    }
}
