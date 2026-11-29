// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

/// <summary>One Apple account per VitalStream account, and an Apple account belongs to at most one of them.</summary>
public sealed class AppleAccountConfiguration : IEntityTypeConfiguration<AppleAccount>
{
    public void Configure(EntityTypeBuilder<AppleAccount> builder)
    {
        builder.ToTable("apple_accounts");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Subject).HasMaxLength(255);
        builder.Property(e => e.Email).HasMaxLength(320);
        builder.HasIndex(e => e.Subject).IsUnique();
        builder.HasIndex(e => e.UserId).IsUnique();
    }
}
