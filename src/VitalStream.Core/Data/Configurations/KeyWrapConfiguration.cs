// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class KeyWrapConfiguration : IEntityTypeConfiguration<KeyWrap>
{
    public void Configure(EntityTypeBuilder<KeyWrap> builder)
    {
        // A credential opens group keys only, never the root key; passphrase and recovery code open the root key only.
        builder.ToTable("key_wraps", table =>
        {
            table.HasCheckConstraint("ck_key_wraps_credential", "(kind = 'Credential') = (credential_id IS NOT NULL)");
            table.HasCheckConstraint("ck_key_wraps_target", "(kind = 'Credential') = (\"group\" IS NOT NULL)");
            table.HasCheckConstraint("ck_key_wraps_group_epoch", "(\"group\" IS NULL) = (group_epoch IS NULL)");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Kdf).HasColumnType("jsonb");
        builder.HasOne<GroupKey>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.Group, e.GroupEpoch })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApiCredential>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.CredentialId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
