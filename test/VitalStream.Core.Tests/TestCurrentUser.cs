// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

public sealed record TestCurrentUser(Guid? UserId) : ICurrentUser;
