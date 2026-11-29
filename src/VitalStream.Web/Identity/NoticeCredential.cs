// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>The API credential a notice is about: its id and the name the owner gave it (owner text: encode it).</summary>
public sealed record NoticeCredential(Guid Id, string Name);
