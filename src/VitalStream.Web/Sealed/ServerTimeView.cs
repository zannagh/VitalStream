// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sealed;

/// <summary>The server's clock, for a browser reader whose signed time was more than two minutes off.</summary>
public sealed record ServerTimeView(long ServerTimeMs);
