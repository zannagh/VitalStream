// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class CredentialGrantRowConfiguration : IEntityTypeConfiguration<CredentialGrantRow>, IEntityTypeConfiguration<CredentialGrantWrap>
{
    public void Configure(EntityTypeBuilder<CredentialGrantRow> builder)
    {
        builder.ToTable("credential_grants");
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.UserId, e.CredentialId }).IsUnique();
    }

    // Includes user_id, so a wrap can only belong to a grant of its own account; it goes with its grant.
    public void Configure(EntityTypeBuilder<CredentialGrantWrap> builder)
    {
        builder.ToTable("credential_grant_wraps");
        builder.HasKey(e => e.Id);
        builder.HasOne<CredentialGrantRow>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.GrantId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
