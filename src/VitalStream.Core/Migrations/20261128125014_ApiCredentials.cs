// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Key material, use and revoke reason of API credentials (access key wrapped under the secret and sealed under the
    /// root key), and notices that name a credential; a revoked credential keeps no key material, and a trigger refuses
    /// new or changed key wraps for it. <c>row_mac</c> is the integrity tag the server keeps over the credential's
    /// authorising fields, under a key that is not in the database.
    /// </summary>
    public partial class ApiCredentials : Migration
    {
        // A revoked credential must never get key material back, whatever writes the row; the check constraint covers the
        // credential row itself, this covers its group wraps.
        private const string RejectRevokedWraps = """
            CREATE FUNCTION vitalstream_reject_revoked_credential_wrap() RETURNS trigger LANGUAGE plpgsql
                SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                IF EXISTS (SELECT 1 FROM api_credentials c
                           WHERE c.id = NEW.credential_id AND c.revoked_at IS NOT NULL) THEN
                    RAISE EXCEPTION 'A revoked credential holds no key wraps.'
                        USING ERRCODE = 'check_violation';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER trg_key_wraps_revoked_credential BEFORE INSERT OR UPDATE ON key_wraps
                FOR EACH ROW WHEN (NEW.credential_id IS NOT NULL)
                EXECUTE FUNCTION vitalstream_reject_revoked_credential_wrap();
            """;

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

            migrationBuilder.AddColumn<byte[]>(
                name: "row_mac",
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

            migrationBuilder.AddCheckConstraint(
                name: "ck_api_credentials_cause_revoked",
                table: "api_credentials",
                sql: "NOT revoked_for_cause OR revoked_at IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_notices_api_credentials_user_id_credential_id",
                table: "notices",
                columns: new[] { "user_id", "credential_id" },
                principalTable: "api_credentials",
                principalColumns: new[] { "user_id", "id" });

            migrationBuilder.Sql(RejectRevokedWraps);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_key_wraps_revoked_credential ON key_wraps;
                DROP FUNCTION vitalstream_reject_revoked_credential_wrap();
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_notices_api_credentials_user_id_credential_id",
                table: "notices");

            migrationBuilder.DropIndex(
                name: "IX_notices_user_id_credential_id",
                table: "notices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_api_credentials_revoked_keys",
                table: "api_credentials");

            migrationBuilder.DropCheckConstraint(
                name: "ck_api_credentials_cause_revoked",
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

            migrationBuilder.DropColumn(
                name: "row_mac",
                table: "api_credentials");
        }
    }
}
