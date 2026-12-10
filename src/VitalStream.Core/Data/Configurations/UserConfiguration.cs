// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.ContextDataEnabled).HasDefaultValue(false);
        builder.Property(e => e.KeyAuthority).HasDefaultValue(KeyAuthority.Server);
        builder.Property(e => e.AccountState).HasDefaultValue(AccountState.Ready);
    }
}
