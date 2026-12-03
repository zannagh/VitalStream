// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class WebhookConfiguration : IEntityTypeConfiguration<Webhook>
{
    public void Configure(EntityTypeBuilder<Webhook> builder)
    {
        builder.ToTable("webhooks");
        builder.HasKey(e => e.Id);
        builder.HasAlternateKey(e => new { e.UserId, e.Id });
        builder.Property(e => e.Url).HasMaxLength(2048);
        builder.HasIndex(e => e.CredentialId).IsUnique();
        builder.HasOne<ApiCredential>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.CredentialId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
