// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>An account moved to phone keys with an API reader and a webhook made before the move.</summary>
internal sealed record MovedWithClients(
    Guid UserId, Browser Browser, SyntheticPhone Phone, Guid ReaderId, Guid HookId, Guid HookCredentialId, MovedChange2 Change2)
{
    public override string ToString() => nameof(MovedWithClients);
}
