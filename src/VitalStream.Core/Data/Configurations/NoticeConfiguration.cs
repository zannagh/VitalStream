// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class NoticeConfiguration : IEntityTypeConfiguration<Notice>
{
    public void Configure(EntityTypeBuilder<Notice> builder)
    {
        builder.ToTable("notices");
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.UserId, e.CreatedAt });

        // Includes user_id, so a notice can only name a device of its own account.
        builder.HasOne<Device>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.DeviceId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApiCredential>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.CredentialId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
