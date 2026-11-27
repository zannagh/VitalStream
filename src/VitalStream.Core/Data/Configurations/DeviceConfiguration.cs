// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("devices");
        builder.HasKey(e => e.Id);
        builder.HasAlternateKey(e => new { e.UserId, e.Id });

        // A device is looked up by token hash before anyone is signed in, so a hash must name one device across all users.
        builder.HasIndex(e => e.TokenHash).IsUnique();
        builder.HasIndex(e => e.PendingTokenHash).IsUnique();
    }
}
