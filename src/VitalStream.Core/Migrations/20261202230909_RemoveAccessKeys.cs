// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>Drops the access key columns: group keys are sealed straight to a receiver's public key.</summary>
    public partial class RemoveAccessKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_api_credentials_revoked_keys",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "access_wrap_ciphertext",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "access_wrap_nonce",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "sealed_access_key",
                table: "api_credentials");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "access_wrap_ciphertext",
                table: "api_credentials",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "access_wrap_nonce",
                table: "api_credentials",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "sealed_access_key",
                table: "api_credentials",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_credentials_revoked_keys",
                table: "api_credentials",
                sql: "revoked_at IS NULL OR (access_wrap_nonce IS NULL AND access_wrap_ciphertext IS NULL AND sealed_access_key IS NULL)");
        }
    }
}
