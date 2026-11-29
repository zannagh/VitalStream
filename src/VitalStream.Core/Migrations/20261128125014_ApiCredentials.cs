// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Key material, use and revoke reason of API credentials (access key wrapped under the secret and sealed under the
    /// root key), and notices that name a credential; a revoked credential keeps no key material.
    /// </summary>
    public partial class ApiCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "credential_id",
                table: "notices",
                type: "uuid",
                nullable: true);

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

            migrationBuilder.AddColumn<int>(
                name: "key_epoch",
                table: "api_credentials",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string[]>(
                name: "known_networks",
                table: "api_credentials",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_used_at",
                table: "api_credentials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "revoked_for_cause",
                table: "api_credentials",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "sealed_access_key",
                table: "api_credentials",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_notices_user_id_credential_id",
                table: "notices",
                columns: new[] { "user_id", "credential_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_credentials_revoked_keys",
                table: "api_credentials",
                sql: "revoked_at IS NULL OR (access_wrap_nonce IS NULL AND access_wrap_ciphertext IS NULL AND sealed_access_key IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_notices_api_credentials_user_id_credential_id",
                table: "notices",
                columns: new[] { "user_id", "credential_id" },
                principalTable: "api_credentials",
                principalColumns: new[] { "user_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_notices_api_credentials_user_id_credential_id",
                table: "notices");

            migrationBuilder.DropIndex(
                name: "IX_notices_user_id_credential_id",
                table: "notices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_api_credentials_revoked_keys",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "credential_id",
                table: "notices");

            migrationBuilder.DropColumn(
                name: "access_wrap_ciphertext",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "access_wrap_nonce",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "key_epoch",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "known_networks",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "last_used_at",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "revoked_for_cause",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "sealed_access_key",
                table: "api_credentials");
        }
    }
}
