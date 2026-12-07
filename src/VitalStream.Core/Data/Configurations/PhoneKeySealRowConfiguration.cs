// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class PhoneKeySealRowConfiguration : IEntityTypeConfiguration<PhoneKeySealRow>
{
    public void Configure(EntityTypeBuilder<PhoneKeySealRow> builder)
    {
        builder.ToTable("phone_key_seals");
        builder.HasKey(e => new { e.UserId, e.Id });
        builder.HasIndex(e => new { e.UserId, e.KeyEpoch, e.Target, e.GroupEpoch }).IsUnique();
    }
}
