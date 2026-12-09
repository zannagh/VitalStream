// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class HistoryRetirementConfiguration : IEntityTypeConfiguration<HistoryRetirement>
{
    public void Configure(EntityTypeBuilder<HistoryRetirement> builder)
    {
        builder.ToTable("history_retirements");
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => e.UserId);
    }
}
