// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Devices;

/// <summary>A browser's request, key and secret, as its QR shows them, and the secret its reads are signed with.</summary>
internal sealed record BrowserApproval(Guid RequestId, byte[] PublicKey, byte[] Secret, byte[] AuthSecret);
