// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Data;

/// <summary>The account on whose behalf the database is accessed. Authentication supplies the implementation.</summary>
public interface ICurrentUser
{
    /// <summary>Gets the signed-in account, or null. With null, no user-owned row is visible.</summary>
    Guid? UserId { get; }
}
