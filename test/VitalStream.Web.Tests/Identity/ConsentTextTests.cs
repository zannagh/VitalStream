// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Configuration;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The consent text: what it says, and the operator's details filled in or left neutral.</summary>
public sealed class ConsentTextTests
{
    [Fact]
    public void WithoutOperatorSettings_TheTextNamesTheOperatorNeutrally_AndLinksNoPolicy()
    {
        var text = ConsentText.Text(new ConsentOptions());

        Assert.Contains("Who is responsible: the operator of this server.", text, StringComparison.Ordinal);
        Assert.Contains("go to the operator of this server.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("privacy policy", text, StringComparison.Ordinal);
        Assert.Null(ConsentText.PrivacyPolicyLink(new ConsentOptions()));
    }

    [Fact]
    public void WithOperatorSettings_TheTextNamesThem_AndEndsWithTheirPolicy()
    {
        var options = new ConsentOptions
        {
            OperatorName = " Example Health ",
            OperatorContact = "privacy@example.org",
            PrivacyPolicyUrl = "https://example.org/privacy",
        };

        var text = ConsentText.Text(options);

        Assert.Contains("Who is responsible: Example Health, the operator of this server.", text, StringComparison.Ordinal);
        Assert.Contains("go to Example Health at privacy@example.org.", text, StringComparison.Ordinal);
        Assert.EndsWith("The operator's privacy policy: https://example.org/privacy", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AContactWithoutAName_GoesWithTheNeutralName()
    {
        var text = ConsentText.Text(new ConsentOptions { OperatorName = "  ", OperatorContact = "ops@example.org" });

        Assert.Contains("Who is responsible: the operator of this server.", text, StringComparison.Ordinal);
        Assert.Contains("go to the operator of this server at ops@example.org.", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://example.org/privacy")]
    [InlineData("/privacy")]
    [InlineData("javascript:alert(1)")]
    public void APolicyLinkThatIsNotHttps_IsLeftOut(string link)
    {
        var options = new ConsentOptions { PrivacyPolicyUrl = link };

        Assert.Null(ConsentText.PrivacyPolicyLink(options));
        Assert.DoesNotContain(link, ConsentText.Text(options), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GDPR Art. 9(2)(a)")]
    [InlineData("your iPhone seals every record before uploading it, using keys your iPhone controls.")]
    [InlineData("The server stores public keys and locked copies of private keys it cannot open.")]
    [InlineData("The server stores these records from your iPhone sealed and cannot read their values.")]
    [InlineData("When a program you gave write access sends a value through the API, the server receives it in readable form, checks it, and encrypts it for your iPhone before storing it.")]
    [InlineData("the operation, data type, start and end times for a write, record ID for a delete, which program asked, and the request status.")]
    [InlineData("its start and end time, its size")]
    [InlineData("phones (model and iOS version)")]
    [InlineData("Location and device events are off unless you turn them on. They are sealed and padded to one size. The server sees their kind and time to the minute.")]
    [InlineData("Workout routes uploaded from Health are sealed like other health records, and the server sees their start and end times.")]
    [InlineData("logs hold no IP addresses")]
    [InlineData("it is deleted 7 days later")]
    [InlineData("setup is not finished within 7 days is deleted")]
    [InlineData("operator's backups")]
    [InlineData("cannot export your account yet")]
    [InlineData("not a medical device")]
    public void TheText_SaysWhatTheServerSeesAndKeeps(string phrase)
    {
        Assert.Contains(phrase, ConsentText.Text(new ConsentOptions()), StringComparison.Ordinal);
    }

    [Fact]
    public void TheVersion_IdentifiesTheCurrentText()
    {
        Assert.Equal("2026-12-29", ConsentText.Version);
        Assert.DoesNotContain("PLACEHOLDER", ConsentText.Text(new ConsentOptions()), StringComparison.OrdinalIgnoreCase);
    }
}
