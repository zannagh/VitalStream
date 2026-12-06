// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>The query of a sample page as the client sent it: type, range in microseconds UTC, page size and cursor.</summary>
public sealed record SampleQuery(string Type, long? FromUs, long? ToUs, int? Limit, string? Cursor);
