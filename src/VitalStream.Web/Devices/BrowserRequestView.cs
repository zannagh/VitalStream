// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>A request's state (<c>pending</c>, <c>granted</c> or <c>expired</c>), its grant once granted, and its end.</summary>
public sealed record BrowserRequestView(Guid RequestId, string State, Guid? GrantId, long ExpiresAtMs);
