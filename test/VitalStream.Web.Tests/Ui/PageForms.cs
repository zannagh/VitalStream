// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.RegularExpressions;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Reads pages and submits their forms with the page's own antiforgery token, as a browser without script does.</summary>
internal static partial class PageForms
{
    public const string TokenField = "__RequestVerificationToken";

    public static async Task<PageResult> OpenAsync(this Browser browser, string path)
    {
        using var response = await browser.GetAsync(path);
        return await ReadAsync(response);
    }

    /// <summary>
    /// Submits the form named <paramref name="handler"/> to <paramref name="path"/>, with the token of
    /// <paramref name="path"/> as served now.
    /// </summary>
    public static async Task<PageResult> SubmitAsync(
        this Browser browser,
        string path,
        string handler,
        params (string Name, string Value)[] fields)
    {
        var page = await browser.OpenAsync(path);
        var all = fields.Select(f => KeyValuePair.Create(f.Name, f.Value))
            .Append(KeyValuePair.Create("_handler", handler))
            .Append(KeyValuePair.Create(TokenField, Token(page.Html)));
        using var response = await browser.PostFormAsync(path, all);
        return await ReadAsync(response);
    }

    public static string Token(string html) => Hidden(html, TokenField);

    /// <summary>The value of the input called <paramref name="name"/>, decoded.</summary>
    public static string Hidden(string html, string name)
    {
        var input = InputTag().Matches(html).Select(m => m.Value)
            .First(tag => tag.Contains("name=\"" + name + "\"", StringComparison.Ordinal));
        return WebUtility.HtmlDecode(ValueAttribute().Match(input).Groups[1].Value);
    }

    /// <summary>The text of the first element with the class "secret": a passphrase or a code.</summary>
    public static string Secret(string html) => WebUtility.HtmlDecode(SecretText().Match(html).Groups[1].Value);

    private static async Task<PageResult> ReadAsync(HttpResponseMessage response)
    {
        var location = response.Headers.Location is { } target
            ? target.IsAbsoluteUri ? target.PathAndQuery : target.OriginalString
            : null;
        var html = await response.Content.ReadAsStringAsync();
        MarkupAssert.AddressesFromRoot(location, html);
        return new PageResult(response.StatusCode, location, html);
    }

    [GeneratedRegex("<input[^>]*>")]
    private static partial Regex InputTag();

    [GeneratedRegex(" value=\"([^\"]*)\"")]
    private static partial Regex ValueAttribute();

    [GeneratedRegex("class=\"secret\"[^>]*>([^<]*)<")]
    private static partial Regex SecretText();
}
