// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class OneTimeTokenConfiguration : IEntityTypeConfiguration<OneTimeToken>
{
    public void Configure(EntityTypeBuilder<OneTimeToken> builder)
    {
        builder.ToTable("one_time_tokens", table =>
            table.HasCheckConstraint("ck_one_time_tokens_owner", "(purpose = 'Setup') = (user_id IS NULL)"));
        builder.HasKey(e => e.IdHash);

        // Only one setup token can exist, so two instances starting at once cannot both issue one.
        builder.HasIndex(e => e.Purpose).IsUnique().HasFilter("purpose = 'Setup'");
    }
}
