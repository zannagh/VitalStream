// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class PhoneKitRenewalRowConfiguration : IEntityTypeConfiguration<PhoneKitRenewalRow>
{
    public void Configure(EntityTypeBuilder<PhoneKitRenewalRow> builder)
    {
        builder.ToTable("phone_kit_renewals");
        builder.HasKey(e => e.UserId);
    }
}
