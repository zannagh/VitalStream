// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Sessions;

/// <summary>A new session row and the secret for its cookie, which exists only here and in the browser.</summary>
public sealed record IssuedSession(Session Session, string Token);
