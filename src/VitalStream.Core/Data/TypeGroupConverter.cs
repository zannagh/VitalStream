// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data;

/// <summary>Stores a <see cref="TypeGroup"/> under its name in <see cref="TypeGroupNames"/>.</summary>
public sealed class TypeGroupConverter : ValueConverter<TypeGroup, string>
{
    public TypeGroupConverter()
        : base(group => TypeGroupNames.NameOf(group), name => TypeGroupNames.Parse(name))
    {
    }
}
