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

        // The API change feed reads each readable group on its own, so rows of other groups are never walked.
        builder.HasIndex(e => new { e.UserId, e.Group, e.ChangeSeq });

        // While context data is off, a feed keeps only the deletions of those groups; this finds them without walking the
        // stored rows.
        builder.HasIndex(e => new { e.UserId, e.Group, e.ChangeSeq }, "ix_samples_user_id_group_change_seq_deleted").HasFilter("deleted_at IS NOT NULL");

        // An overlap query is "start < to and end > from". Samples that start inside the range come from the start index;
        // those that started before it and still run come from a GiST index on the open span (start, end), created in
        // the ApiReadIndexes migration, so no query walks older history. The end index serves the latest end of a type.
        builder.HasIndex(e => new { e.UserId, e.Type, e.StartUs });
        builder.HasIndex(e => new { e.UserId, e.Type, e.EndUs });

        // For the purge jobs, which look for old deletions across all users.
        builder.HasIndex(e => e.DeletedAt).HasFilter("deleted_at IS NOT NULL");
        builder.HasIndex(e => new { e.UserId, e.UploadedByDevice, e.UploadedAt });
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
