// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

public enum WebhookState
{
    Active,

    /// <summary>Paused by the owner.</summary>
    Paused,

    /// <summary>Paused by the server after too many failed attempts in a row.</summary>
    Failing,
}
