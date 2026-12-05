// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// Why phone-signed manifests were refused: a <c>PhoneManifestRefusal</c> name, or <c>Handover</c> for an account whose
/// keys the server made.
/// </summary>
public sealed record PhoneManifestRefused(string Reason);
