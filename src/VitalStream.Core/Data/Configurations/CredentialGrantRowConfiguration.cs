// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class CredentialGrantRowConfiguration : IEntityTypeConfiguration<CredentialGrantRow>
{
    public void Configure(EntityTypeBuilder<CredentialGrantRow> builder)
    {
        builder.ToTable("credential_grants");
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.UserId, e.CredentialId }).IsUnique();
    }
}
