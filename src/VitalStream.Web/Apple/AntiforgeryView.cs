// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Apple;

/// <summary>The request token for the antiforgery header; its cookie half is set with it.</summary>
public sealed record AntiforgeryView(string Token, string HeaderName);
