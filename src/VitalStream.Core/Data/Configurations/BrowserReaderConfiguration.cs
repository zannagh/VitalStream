// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class BrowserReaderConfiguration :
    IEntityTypeConfiguration<BrowserReaderRequest>, IEntityTypeConfiguration<BrowserGrantRow>, IEntityTypeConfiguration<BrowserGrantWrap>
{
    public void Configure(EntityTypeBuilder<BrowserReaderRequest> builder)
    {
        builder.ToTable("browser_reader_requests");
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.UserId, e.ExpiresAt });
    }

    public void Configure(EntityTypeBuilder<BrowserGrantRow> builder)
    {
        builder.ToTable("browser_grants");
        builder.HasKey(e => e.Id);
    }

    // Includes user_id, so a wrap can only belong to a grant of its own account; it goes with its grant.
    public void Configure(EntityTypeBuilder<BrowserGrantWrap> builder)
    {
        builder.ToTable("browser_grant_wraps");
        builder.HasKey(e => e.Id);
        builder.HasOne<BrowserGrantRow>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.GrantId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
