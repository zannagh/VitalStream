// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class PhoneManifestRowConfiguration : IEntityTypeConfiguration<PhoneManifestRow>
{
    public void Configure(EntityTypeBuilder<PhoneManifestRow> builder)
    {
        builder.ToTable("phone_manifests");
        builder.HasKey(e => new { e.UserId, e.Counter });
    }
}
