// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

public enum WebhookEvent
{
    /// <summary>New and deleted records of the hook's groups.</summary>
    Records,

    /// <summary>A test asked for by the owner; carries no records.</summary>
    Ping,
}
