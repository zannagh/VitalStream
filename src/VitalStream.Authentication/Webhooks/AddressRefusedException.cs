// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>The target's name resolves to nothing, or to an address a webhook may not reach. Names neither.</summary>
public sealed class AddressRefusedException : IOException
{
    public AddressRefusedException()
        : base("The webhook's target address is not allowed.")
    {
    }
}
