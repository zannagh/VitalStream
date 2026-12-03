// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Hosting;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Series;

/// <summary>
/// <c>POST /account/data/series</c>: the numbers of one type over a range, for the chart on the data page. It reads the
/// session cookie, so besides the origin check it wants the page's antiforgery token (401, 400), a body of at most
/// <see cref="MaxBodyBytes"/> (413) and an unlocked session (403). It has limits of its own, per client and per account
/// (429), so charts never use up the budget of sign-in, unlock and lock, and
/// <see cref="SeriesGate"/> bounds how many run at once (429 for the account, 503 for the server; 503 also past the
/// deadline). Refusals are bare statuses.
/// </summary>
public static class SeriesEndpoints
{
    public const string Path = "/account/data/series";

    public const int MaxBodyBytes = 1024;

    private const string CategoryPrefix = "HKCategoryTypeIdentifier";

    public static void MapSeries(this WebApplication app, IdentityLimiters limiters) =>
        app.MapGroup("/account/data")
            .AddEndpointFilter(new ClientBudgetFilter(limiters.SeriesClients, exemptSignedInReads: false))
            .MapPost("/series", ReadAsync);

    private static async Task<IResult> ReadAsync(
        HttpContext http,
        RequestUser user,
        IAntiforgery antiforgery,
        KeyVault vault,
        IdentityLimiters limits,
        SeriesGate gate,
        SampleRangeReader reader)
    {
        if (user is not { UserId: { } userId, SessionId: { } sessionId })
        {
            return Results.Unauthorized();
        }

        if (!limits.SeriesAccounts.TryAcquire(IdentityLimiters.AccountKey(userId)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!RequestBodyLimit.TryApply(http, MaxBodyBytes))
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (!await antiforgery.IsRequestValidAsync(http) || await BodyAsync(http) is not { IsValid: true } request)
        {
            return Results.BadRequest();
        }

        if (!vault.IsUnlocked(sessionId, userId))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        switch (gate.TryEnter(userId))
        {
            case SeriesStart.AccountBusy:
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            case SeriesStart.ServerBusy:
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            return await AnswerAsync(reader, userId, sessionId, request, http);
        }
        finally
        {
            gate.Leave(userId);
        }
    }

    // InvalidOperationException is what a charset the server does not know throws.
    private static async Task<SeriesRequest?> BodyAsync(HttpContext http)
    {
        if (!http.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await http.Request.ReadFromJsonAsync<SeriesRequest>(http.RequestAborted);
        }
        catch (Exception exception) when (exception is JsonException or BadHttpRequestException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<IResult> AnswerAsync(SampleRangeReader reader, Guid userId, Guid sessionId, SeriesRequest request, HttpContext http)
    {
        var query = new SampleQuery(request.Type!, request.FromUs ?? long.MinValue, request.BeforeUs ?? long.MaxValue);
        try
        {
            var read = await reader.ReadAsync(
                userId, sessionId, query, () => new SeriesCollector(), (collector, sample) => collector.Add(sample), http.RequestAborted);
            if (read is null)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(View(request, read));
        }
        catch (TimeoutException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static SeriesView View(SeriesRequest request, SampleRangeRead<SeriesCollector> read)
    {
        var points = read.Collected.OldestFirst();
        var bucketed = points.Count > SeriesBucketing.MaxRawPoints;
        var floor = request.FromUs ?? long.MinValue;
        var width = bucketed ? SeriesBucketing.Width(points, floor) : 0;
        var stopped = read.Stop != SampleRangeStop.None;
        return new SeriesView(
            bucketed ? SeriesView.Bucketed : SeriesView.Raw,
            request.FromUs,
            request.BeforeUs,
            read.Collected.Unit ?? string.Empty,
            request.Type!.StartsWith(CategoryPrefix, StringComparison.Ordinal),
            read.Rows,
            bucketed ? [] : points,
            bucketed ? SeriesBucketing.Of(points, width, floor) : [],
            width,
            read.Collected.Omitted,
            stopped ? read.Stop.ToString().ToLowerInvariant() : null,
            stopped ? read.OldestReadUs : null,
            points.Count(p => p.StartUs < floor));
    }
}
