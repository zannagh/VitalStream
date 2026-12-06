// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// Why a browser grant was refused: a reason of the shared vector (<c>malformed</c>, <c>bad_signature</c>, …), or one of the
/// server's: <c>no_manifest</c>, <c>unknown_request</c>, <c>answered</c>, <c>other_request</c>, <c>key_epoch</c>,
/// <c>group_epoch</c>, <c>not_listed</c>, <c>wraps</c>, <c>id_taken</c>, <c>too_many</c>.
/// </summary>
public sealed record BrowserGrantRefused(string Reason);
