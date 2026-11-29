// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class ApiCredentialConfiguration : IEntityTypeConfiguration<ApiCredential>
{
    public void Configure(EntityTypeBuilder<ApiCredential> builder)
    {
        // A revoked credential keeps no key material, so its secret opens nothing even in a later backup.
        builder.ToTable("api_credentials", table => table.HasCheckConstraint(
            "ck_api_credentials_revoked_keys",
            "revoked_at IS NULL OR (access_wrap_nonce IS NULL AND access_wrap_ciphertext IS NULL AND sealed_access_key IS NULL)"));
        builder.HasKey(e => e.Id);
        builder.HasAlternateKey(e => new { e.UserId, e.Id });
    }
}
