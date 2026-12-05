// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>The body of <c>POST /sync/v1/phone-manifest</c>: signed manifests, base64, oldest first.</summary>
public sealed record PhoneManifestUpload(byte[][]? Manifests);
