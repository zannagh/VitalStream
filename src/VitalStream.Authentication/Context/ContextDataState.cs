// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Context;

/// <summary>Whether context data is on for an account, and how many location points and device events it stores.</summary>
public sealed record ContextDataState(bool Enabled, int Stored);
