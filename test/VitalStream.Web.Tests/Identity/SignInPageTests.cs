// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Web.Security;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The minimal sign-in page keeps to the content security policy.</summary>
public sealed class SignInPageTests
{
    [Fact]
    public async Task Page_IsServedUnderTheStrictPolicy_WithoutInlineScript()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        using var page = await client.GetAsync(new Uri("/signin", UriKind.Relative));
        var html = await page.Content.ReadAsStringAsync();
        using var script = await client.GetAsync(new Uri("/js/passkeys.js", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, page.Headers.GetValues("Content-Security-Policy").Single());
        MarkupAssert.NothingInline(html);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Script_NeverWritesServerTextAsHtml()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        var script = await client.GetStringAsync(new Uri("/js/passkeys.js", UriKind.Relative));

        Assert.DoesNotContain("innerHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("eval(", script, StringComparison.Ordinal);
    }
}
