// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Which browser sent a request, in fixed words of this server made from its user agent ("Firefox on macOS"), for the
/// phone's approval screen. Nothing of the header itself is passed on: what is not recognised is "Unknown browser".
/// </summary>
public static class BrowserNames
{
    public const string Unknown = "Unknown browser";

    // In order: each token is looked for before the ones after it (Edge and Opera also name Chrome, Chrome names Safari).
    private static readonly (string Token, string Name)[] Browsers =
    [
        ("Edg/", "Edge"), ("EdgiOS/", "Edge"), ("OPR/", "Opera"), ("Firefox/", "Firefox"), ("FxiOS/", "Firefox"),
        ("CriOS/", "Chrome"), ("Chrome/", "Chrome"), ("Safari/", "Safari"),
    ];

    // iPhone and iPad before Mac OS X, which they also name; Android before Linux.
    private static readonly (string Token, string Name)[] Systems =
    [
        ("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("CrOS", "ChromeOS"), ("Windows", "Windows"),
        ("Mac OS X", "macOS"), ("Linux", "Linux"),
    ];

    public static string Of(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent))
        {
            return Unknown;
        }

        var browser = Browsers.FirstOrDefault(b => userAgent.Contains(b.Token, StringComparison.Ordinal)).Name;
        var system = Systems.FirstOrDefault(s => userAgent.Contains(s.Token, StringComparison.Ordinal)).Name;
        return (browser, system) switch
        {
            (null, null) => Unknown,
            (null, { } on) => $"A browser on {on}",
            ({ } name, null) => name,
            ({ } name, { } on) => $"{name} on {on}",
        };
    }
}
