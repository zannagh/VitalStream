// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class WebhookUsageConfiguration : IEntityTypeConfiguration<WebhookUsage>
{
    public void Configure(EntityTypeBuilder<WebhookUsage> builder)
    {
        builder.ToTable("webhook_usage");
        builder.HasKey(e => new { e.UserId, e.Meter, e.Scope, e.WindowStart });
    }
}
