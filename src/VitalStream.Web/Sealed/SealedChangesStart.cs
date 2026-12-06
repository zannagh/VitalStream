// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sealed;

/// <summary>A changes cursor at the account's newest change, where a browser's sealed cache starts.</summary>
public sealed record SealedChangesStart(string Cursor);
