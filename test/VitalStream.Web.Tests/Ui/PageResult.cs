// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Web.Tests.Ui;

/// <summary>What a page answered: the status, where it redirects to (path and query), and the HTML.</summary>
internal sealed record PageResult(HttpStatusCode Status, string? Location, string Html)
{
    /// <summary>Gets the HTML with character references resolved, to compare with the words a reader sees.</summary>
    public string Text => WebUtility.HtmlDecode(Html);
}
