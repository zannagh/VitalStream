// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Crypto;

/// <summary>An opened data key and the group and commit tag it was checked against.</summary>
internal sealed record OpenedDataKey(Guid Id, string Group, byte[] Key, byte[] CommitTag);
