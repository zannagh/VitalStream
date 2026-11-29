// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Apple;

/// <summary>A nonce for the app's Apple request, and the handle to send back with the identity token.</summary>
public sealed record AppleAppNonceView(string Nonce, string Handle);
