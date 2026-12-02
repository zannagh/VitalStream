// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// How recent a type's last upload is, as a chip: a label and a style name from the stylesheet. Only the age of the
/// upload counts, never the values.
/// </summary>
public readonly record struct UploadHealth(string Label, string Style)
{
    public static readonly TimeSpan Current = TimeSpan.FromHours(24);

    public static readonly TimeSpan Behind = TimeSpan.FromDays(7);

    public static UploadHealth For(DateTimeOffset lastUpload, DateTimeOffset now) => (now - lastUpload) switch
    {
        var age when age <= Current => new UploadHealth("Up to date", "ok"),
        var age when age <= Behind => new UploadHealth("Behind", "warn"),
        _ => new UploadHealth("Stale", "bad"),
    };
}
