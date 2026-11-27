// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Data;

/// <summary>The default <see cref="ICurrentUser"/>: nobody is signed in, so the query filters match nothing.</summary>
public sealed class AnonymousUser : ICurrentUser
{
    public Guid? UserId => null;
}
