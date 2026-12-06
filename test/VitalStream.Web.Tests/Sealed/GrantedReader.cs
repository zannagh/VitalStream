// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Sealed;

/// <summary>A phone account with one browser reader in force: its browser, phone, chain, grant and the manifest listing it.</summary>
internal sealed record GrantedReader(
    Guid UserId, Browser Browser, SyntheticPhone Phone, SyntheticPhoneChain Chain, Guid GrantId, byte[] Signed, byte[] Manifest);
