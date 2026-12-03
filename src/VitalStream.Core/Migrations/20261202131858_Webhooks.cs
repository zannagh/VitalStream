// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>Webhooks and their delivery log, with the owner guard every user-owned table has.</summary>
    public partial class Webhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "webhook_id",
                table: "api_credentials",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "webhooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    sealed_signing_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    start_seq = table.Column<long>(type: "bigint", nullable: false),
                    cursor = table.Column<long>(type: "bigint", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    consecutive_failures = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    leased_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    row_mac = table.Column<byte[]>(type: "bytea", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhooks", x => x.id);
                    table.UniqueConstraint("AK_webhooks_user_id_id", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "FK_webhooks_api_credentials_user_id_credential_id",
                        columns: x => new { x.user_id, x.credential_id },
                        principalTable: "api_credentials",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_webhooks_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "webhook_deliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    webhook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @event = table.Column<string>(name: "event", type: "text", nullable: false),
                    after_seq = table.Column<long>(type: "bigint", nullable: false),
                    through_seq = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    http_status = table.Column<int>(type: "integer", nullable: true),
                    failure = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_deliveries", x => x.id);
                    table.ForeignKey(
                        name: "FK_webhook_deliveries_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_webhook_deliveries_webhooks_user_id_webhook_id",
                        columns: x => new { x.user_id, x.webhook_id },
                        principalTable: "webhooks",
                        principalColumns: new[] { "user_id", "id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_user_id_webhook_id_created_at",
                table: "webhook_deliveries",
                columns: new[] { "user_id", "webhook_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_webhooks_credential_id",
                table: "webhooks",
                column: "credential_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_webhooks_user_id_credential_id",
                table: "webhooks",
                columns: new[] { "user_id", "credential_id" });

            foreach (var table in new[] { "webhooks", "webhook_deliveries" })
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER trg_{table}_owner BEFORE UPDATE OF user_id ON {table}
                        FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                        EXECUTE FUNCTION vitalstream_reject_owner_change();
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "webhook_id",
                table: "api_credentials");

            migrationBuilder.DropTable(
                name: "webhook_deliveries");

            migrationBuilder.DropTable(
                name: "webhooks");
        }
    }
}
