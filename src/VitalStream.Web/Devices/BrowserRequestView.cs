// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>
/// A request's account (the browser derives its signing key with it), state (<c>pending</c>, <c>granted</c> or
/// <c>expired</c>), its grant once granted, and its end.
/// </summary>
public sealed record BrowserRequestView(Guid RequestId, Guid UserId, string State, Guid? GrantId, long ExpiresAtMs);
