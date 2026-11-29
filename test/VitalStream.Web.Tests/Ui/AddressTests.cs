// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// Pages have no base element (the policy's <c>base-uri 'none'</c> would block it), so a relative address resolves
/// against the page it is on and breaks below the first path segment. Every address starts at the root.
/// </summary>
public sealed partial class AddressTests
{
    [Fact]
    public void EveryAddressInThePageSources_StartsAtTheRoot()
    {
        var sources = Directory.EnumerateFiles(Path.Combine(RepositoryPaths.Root(), "src", "VitalStream.Web", "Ui"), "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".razor", StringComparison.Ordinal) || file.EndsWith(".cs", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(sources);
        Assert.All(sources, file => Assert.Empty(RelativeAddress().Matches(File.ReadAllText(file)).Select(m => Path.GetFileName(file) + ": " + m.Value)));
    }

    [Theory]
    [InlineData("<a href=\"sessions\">")]
    [InlineData("<a href=\"\">")]
    [InlineData("<form action=\"setup/confirm\">")]
    [InlineData("<ConfirmCodeForm Action=\"setup/confirm\" />")]
    [InlineData("Navigation.NavigateTo(\"security?done=keys\");")]
    [InlineData("Finish(outcome, \"sessions\");")]
    public void TheGuard_FindsARelativeAddress(string source) => Assert.Matches(RelativeAddress(), source);

    // An attribute or a redirect whose literal value does not begin with "/", "#" or a Razor expression.
    [GeneratedRegex("(?:\\b(?:href|src|action|Action|ConfirmAction)=\"|NavigateTo\\(\"|Finish\\(outcome, \")(?![/#@])[^\"]*\"")]
    private static partial Regex RelativeAddress();
}
