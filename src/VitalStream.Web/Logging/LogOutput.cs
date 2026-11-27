// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Logging;

/// <summary>Where finished log lines go: standard output, unless a test captures them.</summary>
public sealed record LogOutput(TextWriter Writer);
