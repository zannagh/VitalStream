// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class SampleConfiguration : IEntityTypeConfiguration<Sample>
{
    public void Configure(EntityTypeBuilder<Sample> builder)
    {
        // The foreign keys include user_id, so the database itself rejects a reference to another user's row.
        builder.ToTable("samples", table => table.HasCheckConstraint("ck_samples_time_range", "end_us >= start_us"));
        builder.HasKey(e => new { e.UserId, e.Uuid });
        builder.Property(e => e.ChangeSeq).ValueGeneratedOnAddOrUpdate();
        builder.HasIndex(e => new { e.UserId, e.ChangeSeq });

        // An overlap query is "start < to and end > from". The end index spares it from reading all history before "to".
        builder.HasIndex(e => new { e.UserId, e.Type, e.StartUs });
        builder.HasIndex(e => new { e.UserId, e.Type, e.EndUs });

        // For the purge jobs, which look for old deletions across all users.
        builder.HasIndex(e => e.DeletedAt).HasFilter("deleted_at IS NOT NULL");
        builder.HasIndex(e => new { e.UserId, e.UploadedByDevice, e.UploadedAt });

        // For the account's daily upload budget.
        builder.HasIndex(e => new { e.UserId, e.UploadedAt });
        builder.HasOne<DataKey>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.DataKeyId, e.Group })
            .HasPrincipalKey(e => new { e.UserId, e.Id, e.Group })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Device>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.UploadedByDevice })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApiCredential>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.WriteCredentialId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
