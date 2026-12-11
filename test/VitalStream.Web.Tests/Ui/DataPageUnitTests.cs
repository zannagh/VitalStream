// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The unit a type's newest sample names. Every payload is made up.</summary>
public sealed class DataPageUnitTests
{
    [Fact]
    public void ATypeHasTheUnitItsNewestSampleNames_OrNone()
    {
        static DecryptedSample Sample(string? payload) => new(0, 0, payload, false, false, Guid.NewGuid());

        var units = TypeUnits.From(new Dictionary<string, DecryptedSample>
        {
            ["numbered"] = Sample("""{"value":1,"unit":"kg"}"""),
            ["unitless"] = Sample("""{"value":1}"""),
            ["category"] = Sample("""{"kind":"category"}"""),
            ["unreadable"] = Sample(null),
        });

        Assert.Equal([KeyValuePair.Create("numbered", "kg")], units);
    }
}
