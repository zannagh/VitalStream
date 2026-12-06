// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Web.Reader;

/// <summary>
/// The browser reader's built files (web/reader, built into wwwroot/reader): read once from <c>reader-assets.json</c>, so
/// script tags carry the file's integrity. The files are named by their content and served as immutable.
/// </summary>
public sealed class ReaderAssets
{
    public const string Folder = "/reader/";

    public const string ManifestFile = "reader/reader-assets.json";

    public ReaderAssets(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var file = environment.WebRootFileProvider.GetFileInfo(ManifestFile);
        if (!file.Exists)
        {
            throw new InvalidOperationException("The browser reader is not built: wwwroot/" + ManifestFile + " is missing.");
        }

        using var stream = file.CreateReadStream();
        using var document = JsonDocument.Parse(stream);
        Reader = Asset(document.RootElement.GetProperty("reader"));
        Worker = Asset(document.RootElement.GetProperty("worker"));
    }

    /// <summary>Gets the module a page loads.</summary>
    public ReaderAsset Reader { get; }

    /// <summary>Gets the Worker the module starts; Workers take no integrity attribute, the name binds the content.</summary>
    public ReaderAsset Worker { get; }

    /// <summary>Whether a request path is one of the content-named reader files, which may be cached for good.</summary>
    public static bool IsImmutable(PathString path) =>
        path.StartsWithSegments(Folder.TrimEnd('/'), StringComparison.Ordinal) && path.Value!.EndsWith(".js", StringComparison.Ordinal);

    public override string ToString() => nameof(ReaderAssets);

    private static ReaderAsset Asset(JsonElement element)
    {
        var path = element.GetProperty("path").GetString();
        var integrity = element.GetProperty("integrity").GetString();
        return path is not null && path.StartsWith(Folder, StringComparison.Ordinal) && integrity is not null && integrity.StartsWith("sha384-", StringComparison.Ordinal)
            ? new ReaderAsset(path, integrity)
            : throw new InvalidOperationException("The browser reader's asset list is malformed.");
    }
}
